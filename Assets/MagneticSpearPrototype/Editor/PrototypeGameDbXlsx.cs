using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace MagneticSpearPrototypeEditor
{
    /// <summary>
    /// Small Open XML table reader/writer for the prototype design workbook.
    /// It intentionally edits only worksheet XML so the workbook's title rows,
    /// formatting, drawings, and unrelated sheets remain owned by the template.
    /// </summary>
    public static class PrototypeGameDbXlsx
    {
        private const string WorkbookPartPath = "xl/workbook.xml";
        private const string WorkbookRelationshipsPath = "xl/_rels/workbook.xml.rels";
        private const string SharedStringsPartPath = "xl/sharedStrings.xml";

        private static readonly XNamespace OfficeRelationships =
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        private static readonly Regex IdentifierHeader = new(
            "^[A-Za-z_][A-Za-z0-9_]*$",
            RegexOptions.CultureInvariant);

        public sealed class TableWriteRequest
        {
            public TableWriteRequest(
                string sheetName,
                IReadOnlyList<string> headers,
                IEnumerable<IReadOnlyList<object>> rows)
            {
                SheetName = sheetName;
                Headers = headers;
                Rows = rows;
            }

            public string SheetName { get; }
            public IReadOnlyList<string> Headers { get; }
            public IEnumerable<IReadOnlyList<object>> Rows { get; }
        }

        public static IReadOnlyList<IReadOnlyDictionary<string, string>> ReadTable(
            string path,
            string sheetName)
        {
            return ReadTables(path, new[] { sheetName })[sheetName];
        }

        /// <summary>
        /// Reads all requested tables from one workbook package snapshot. A fingerprint
        /// check rejects a concurrent Excel save instead of combining rows from different
        /// workbook generations.
        /// </summary>
        public static IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>>
            ReadTables(string path, IEnumerable<string> sheetNames)
        {
            var fullPath = ValidateWorkbookPath(path);
            if (sheetNames == null)
            {
                throw new ArgumentNullException(nameof(sheetNames));
            }

            var requestedSheets = sheetNames.ToArray();
            if (requestedSheets.Length == 0)
            {
                throw new ArgumentException("At least one worksheet name is required.", nameof(sheetNames));
            }

            var seenSheets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var requestedSheet in requestedSheets)
            {
                ValidateSheetName(requestedSheet);
                if (!seenSheets.Add(requestedSheet))
                {
                    throw new ArgumentException(
                        $"Duplicate worksheet read request: {requestedSheet}", nameof(sheetNames));
                }
            }

            var sourceFingerprint = ComputeFileFingerprint(fullPath);
            var results = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>>(
                StringComparer.OrdinalIgnoreCase);

            using var stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, false);
            var sharedStrings = ReadSharedStrings(archive);
            foreach (var requestedSheet in requestedSheets)
            {
                var sheetPartPath = ResolveWorksheetPartPath(archive, requestedSheet);
                var worksheet = LoadDocument(archive, sheetPartPath);
                var tableRows = ReadWorksheetRows(worksheet, sharedStrings);
                var header = FindLikelyHeader(tableRows);
                if (header == null)
                {
                    throw new InvalidDataException(
                        $"Worksheet '{requestedSheet}' does not contain a recognizable table header.");
                }

                var headers = BuildHeaders(header);
                var rows = new List<IReadOnlyDictionary<string, string>>();
                foreach (var row in tableRows.Where(row => row.RowNumber > header.RowNumber))
                {
                    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var hasTableValue = false;
                    for (var index = 0; index < headers.Count; index++)
                    {
                        var value = row.Values.TryGetValue(header.StartColumn + index, out var cellValue)
                            ? cellValue
                            : string.Empty;
                        values.Add(headers[index], value);
                        hasTableValue |= !string.IsNullOrWhiteSpace(value);
                    }

                    if (hasTableValue)
                    {
                        rows.Add(values);
                    }
                }

                results.Add(requestedSheet, rows);
            }

            archive.Dispose();
            stream.Dispose();
            if (!string.Equals(sourceFingerprint, ComputeFileFingerprint(fullPath),
                    StringComparison.Ordinal))
            {
                throw new IOException(
                    "The Excel workbook changed while Unity was reading it. " +
                    "Unity did not import a mixed snapshot; save one side at a time and retry.");
            }

            return results;
        }

        public static void WriteTable(
            string path,
            string sheetName,
            IReadOnlyList<string> headers,
            IEnumerable<IReadOnlyList<object>> rows)
        {
            WriteTables(path, new[] { new TableWriteRequest(sheetName, headers, rows) });
        }

        /// <summary>
        /// Rewrites several worksheet tables in one temporary package and swaps that
        /// package into place once. This keeps the workbook revision, content hash,
        /// and all editable data sheets atomic even if Excel or a file scanner briefly
        /// touches the destination while Unity is exporting.
        /// </summary>
        public static void WriteTables(string path, IEnumerable<TableWriteRequest> tables)
        {
            var fullPath = ValidateWorkbookPath(path);
            if (tables == null)
            {
                throw new ArgumentNullException(nameof(tables));
            }

            var prepared = new List<PreparedTable>();
            var seenSheets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var table in tables)
            {
                if (table == null)
                {
                    throw new ArgumentException("A table write request is null.", nameof(tables));
                }

                ValidateSheetName(table.SheetName);
                if (!seenSheets.Add(table.SheetName))
                {
                    throw new ArgumentException(
                        $"Duplicate worksheet write request: {table.SheetName}", nameof(tables));
                }

                var normalizedHeaders = ValidateHeaders(table.Headers);
                prepared.Add(new PreparedTable(
                    table.SheetName,
                    normalizedHeaders,
                    MaterializeRows(table.Rows, normalizedHeaders.Count)));
            }

            if (prepared.Count == 0)
            {
                throw new ArgumentException("At least one worksheet table is required.", nameof(tables));
            }

            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
            {
                throw new InvalidOperationException($"Workbook directory could not be resolved: {fullPath}");
            }

            // The temporary package must remain on the same volume so File.Replace is atomic.
            // IOException is deliberately not wrapped; callers use it to report an Excel lock.
            var temporaryPath = Path.Combine(
                directory,
                $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
            var sourceFingerprint = ComputeFileFingerprint(fullPath);

            try
            {
                File.Copy(fullPath, temporaryPath, false);
                if (!string.Equals(sourceFingerprint, ComputeFileFingerprint(temporaryPath),
                        StringComparison.Ordinal))
                {
                    throw new IOException(
                        "The Excel workbook changed while Unity was taking its export snapshot. " +
                        "Save one side at a time and retry.");
                }

                using (var stream = new FileStream(
                           temporaryPath,
                           FileMode.Open,
                           FileAccess.ReadWrite,
                           FileShare.None))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, false))
                {
                    var sharedStrings = ReadSharedStrings(archive);
                    foreach (var table in prepared)
                    {
                        var sheetPartPath = ResolveWorksheetPartPath(archive, table.SheetName);
                        var worksheet = LoadDocument(archive, sheetPartPath);
                        RewriteWorksheetTable(
                            archive,
                            sheetPartPath,
                            worksheet,
                            sharedStrings,
                            table.Headers,
                            table.Rows);
                        RewriteEntry(archive, sheetPartPath, worksheet);
                    }
                }

                ReplaceWorkbookWithRetry(temporaryPath, fullPath, sourceFingerprint);
            }
            finally
            {
                TryDeleteTemporaryFile(temporaryPath);
            }
        }

        private static void ReplaceWorkbookWithRetry(
            string temporaryPath,
            string fullPath,
            string sourceFingerprint)
        {
            const int maximumAttempts = 5;
            for (var attempt = 1; attempt <= maximumAttempts; attempt++)
            {
                try
                {
                    var currentFingerprint = ComputeFileFingerprint(fullPath);
                    if (!string.Equals(currentFingerprint, sourceFingerprint, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException(
                            "The Excel workbook was saved after Unity started exporting. " +
                            "Unity did not overwrite the newer Excel data; resolve the sync conflict and retry.");
                    }

                    File.Replace(temporaryPath, fullPath, null);
                    return;
                }
                catch (IOException) when (attempt < maximumAttempts)
                {
                    Thread.Sleep(50 * attempt);
                }
            }
        }

        private static string ComputeFileFingerprint(string path)
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var sha256 = SHA256.Create();
            return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", string.Empty);
        }

        private static void RewriteWorksheetTable(
            ZipArchive archive,
            string sheetPartPath,
            XDocument worksheet,
            IReadOnlyList<string> sharedStrings,
            IReadOnlyList<string> headers,
            IReadOnlyList<IReadOnlyList<object>> rows)
        {
            var root = worksheet.Root ??
                throw new InvalidDataException($"Worksheet part has no root element: {sheetPartPath}");
            var spreadsheetNamespace = root.Name.Namespace;
            var sheetData = root.Elements()
                .FirstOrDefault(element => element.Name.LocalName == "sheetData") ??
                throw new InvalidDataException($"Worksheet part has no sheetData: {sheetPartPath}");
            var worksheetRows = ReadWorksheetRows(worksheet, sharedStrings);
            var header = FindExactHeader(worksheetRows, headers);
            if (header == null)
            {
                if (worksheetRows.Any(row => row.Values.Values.Any(value =>
                        !string.IsNullOrWhiteSpace(value))))
                {
                    throw new InvalidDataException(
                        $"Worksheet does not contain the expected header row: {string.Join(", ", headers)}");
                }

                var headerElement = new XElement(spreadsheetNamespace + "row");
                headerElement.SetAttributeValue("r", 1);
                sheetData.Add(headerElement);
                header = new TableHeader(headerElement, 1, 1, headers.ToArray());
            }

            var headerRowElement = header.Element;
            var existingDataRows = sheetData.Elements()
                .Where(element => element.Name.LocalName == "row")
                .Where(element => ReadRowNumber(element, 0) > header.RowNumber)
                .OrderBy(element => ReadRowNumber(element, 0))
                .ToArray();
            var templateRow = existingDataRows.FirstOrDefault(element =>
                HasCellInRange(element, header.StartColumn, headers.Count));

            for (var index = 0; index < headers.Count; index++)
            {
                var column = header.StartColumn + index;
                var cell = GetOrCreateCell(
                    headerRowElement,
                    spreadsheetNamespace,
                    column,
                    header.RowNumber);
                SetCellValue(cell, spreadsheetNamespace, headers[index]);
            }

            UpdateRowSpan(headerRowElement, header.StartColumn, headers.Count);
            foreach (var existingDataRow in existingDataRows)
            {
                existingDataRow.Remove();
            }

            for (var index = 0; index < rows.Count; index++)
            {
                var rowNumber = header.RowNumber + index + 1;
                sheetData.Add(CreateDataRow(
                    spreadsheetNamespace,
                    templateRow,
                    header.StartColumn,
                    rowNumber,
                    rows[index]));
            }

            var lastRowNumber = header.RowNumber + rows.Count;
            UpdateWorksheetDimension(worksheet, spreadsheetNamespace);
            UpdateWorksheetAutoFilter(
                worksheet,
                header.StartColumn,
                header.RowNumber,
                headers.Count,
                lastRowNumber);
            UpdateRelatedTables(
                archive,
                sheetPartPath,
                worksheet,
                headers,
                header.StartColumn,
                header.RowNumber,
                lastRowNumber);
        }

        private static XElement CreateDataRow(
            XNamespace spreadsheetNamespace,
            XElement templateRow,
            int startColumn,
            int rowNumber,
            IReadOnlyList<object> values)
        {
            var row = new XElement(spreadsheetNamespace + "row");
            if (templateRow != null)
            {
                foreach (var attribute in templateRow.Attributes())
                {
                    if (attribute.Name.LocalName == "r" || attribute.Name.LocalName == "spans")
                    {
                        continue;
                    }

                    row.SetAttributeValue(attribute.Name, attribute.Value);
                }
            }

            row.SetAttributeValue("r", rowNumber);
            row.SetAttributeValue("spans", $"{startColumn}:{startColumn + values.Count - 1}");
            for (var index = 0; index < values.Count; index++)
            {
                var column = startColumn + index;
                var templateCell = templateRow == null
                    ? null
                    : FindCell(templateRow, column);
                var cell = new XElement(spreadsheetNamespace + "c");
                if (templateCell != null)
                {
                    foreach (var attribute in templateCell.Attributes())
                    {
                        if (attribute.Name.LocalName == "r" || attribute.Name.LocalName == "t")
                        {
                            continue;
                        }

                        cell.SetAttributeValue(attribute.Name, attribute.Value);
                    }
                }

                cell.SetAttributeValue("r", ToCellReference(column, rowNumber));
                SetCellValue(cell, spreadsheetNamespace, values[index]);
                row.Add(cell);
            }

            return row;
        }

        private static void SetCellValue(XElement cell, XNamespace spreadsheetNamespace, object value)
        {
            cell.RemoveNodes();
            if (value == null)
            {
                cell.SetAttributeValue("t", null);
                return;
            }

            if (value is bool boolean)
            {
                cell.SetAttributeValue("t", "b");
                cell.Add(new XElement(spreadsheetNamespace + "v", boolean ? "1" : "0"));
                return;
            }

            if (TryFormatNumber(value, out var number))
            {
                cell.SetAttributeValue("t", null);
                cell.Add(new XElement(spreadsheetNamespace + "v", number));
                return;
            }

            var text = value is IFormattable formattable
                ? formattable.ToString(null, CultureInfo.InvariantCulture)
                : value.ToString();
            cell.SetAttributeValue("t", "inlineStr");
            var textElement = new XElement(spreadsheetNamespace + "t", text ?? string.Empty);
            if (!string.IsNullOrEmpty(text) &&
                (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[text.Length - 1])))
            {
                textElement.SetAttributeValue(XNamespace.Xml + "space", "preserve");
            }

            cell.Add(new XElement(spreadsheetNamespace + "is", textElement));
        }

        private static bool TryFormatNumber(object value, out string formatted)
        {
            switch (value)
            {
                case byte byteValue:
                    formatted = byteValue.ToString(CultureInfo.InvariantCulture);
                    return true;
                case sbyte signedByteValue:
                    formatted = signedByteValue.ToString(CultureInfo.InvariantCulture);
                    return true;
                case short shortValue:
                    formatted = shortValue.ToString(CultureInfo.InvariantCulture);
                    return true;
                case ushort unsignedShortValue:
                    formatted = unsignedShortValue.ToString(CultureInfo.InvariantCulture);
                    return true;
                case int integerValue:
                    formatted = integerValue.ToString(CultureInfo.InvariantCulture);
                    return true;
                case uint unsignedIntegerValue:
                    formatted = unsignedIntegerValue.ToString(CultureInfo.InvariantCulture);
                    return true;
                case long longValue:
                    formatted = longValue.ToString(CultureInfo.InvariantCulture);
                    return true;
                case ulong unsignedLongValue:
                    formatted = unsignedLongValue.ToString(CultureInfo.InvariantCulture);
                    return true;
                case decimal decimalValue:
                    formatted = decimalValue.ToString(CultureInfo.InvariantCulture);
                    return true;
                case float floatValue when !float.IsNaN(floatValue) && !float.IsInfinity(floatValue):
                    formatted = floatValue.ToString("R", CultureInfo.InvariantCulture);
                    return true;
                case double doubleValue when !double.IsNaN(doubleValue) && !double.IsInfinity(doubleValue):
                    formatted = doubleValue.ToString("R", CultureInfo.InvariantCulture);
                    return true;
                default:
                    formatted = null;
                    return false;
            }
        }

        private static IReadOnlyList<IReadOnlyList<object>> MaterializeRows(
            IEnumerable<IReadOnlyList<object>> rows,
            int expectedColumnCount)
        {
            if (rows == null)
            {
                throw new ArgumentNullException(nameof(rows));
            }

            var result = new List<IReadOnlyList<object>>();
            var rowIndex = 0;
            foreach (var row in rows)
            {
                if (row == null)
                {
                    throw new ArgumentException($"Table row {rowIndex + 1} is null.", nameof(rows));
                }

                if (row.Count != expectedColumnCount)
                {
                    throw new ArgumentException(
                        $"Table row {rowIndex + 1} has {row.Count} values; expected {expectedColumnCount}.",
                        nameof(rows));
                }

                result.Add(row.ToArray());
                rowIndex++;
            }

            return result;
        }

        private static IReadOnlyList<string> ValidateHeaders(IReadOnlyList<string> headers)
        {
            if (headers == null)
            {
                throw new ArgumentNullException(nameof(headers));
            }

            if (headers.Count == 0)
            {
                throw new ArgumentException("At least one table header is required.", nameof(headers));
            }

            var normalized = new List<string>(headers.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < headers.Count; index++)
            {
                var header = headers[index]?.Trim();
                if (string.IsNullOrEmpty(header))
                {
                    throw new ArgumentException($"Table header {index + 1} is empty.", nameof(headers));
                }

                if (!seen.Add(header))
                {
                    throw new ArgumentException($"Duplicate table header: {header}", nameof(headers));
                }

                normalized.Add(header);
            }

            return normalized;
        }

        private static IReadOnlyList<WorksheetRow> ReadWorksheetRows(
            XDocument worksheet,
            IReadOnlyList<string> sharedStrings)
        {
            var root = worksheet.Root ?? throw new InvalidDataException("Worksheet XML has no root element.");
            var spreadsheetNamespace = root.Name.Namespace;
            var sheetData = root.Elements()
                .FirstOrDefault(element => element.Name.LocalName == "sheetData");
            if (sheetData == null)
            {
                return Array.Empty<WorksheetRow>();
            }

            var rows = new List<WorksheetRow>();
            var fallbackRowNumber = 0;
            foreach (var rowElement in sheetData.Elements()
                         .Where(element => element.Name.LocalName == "row"))
            {
                var rowNumber = ReadRowNumber(rowElement, fallbackRowNumber + 1);
                fallbackRowNumber = rowNumber;
                var values = new SortedDictionary<int, string>();
                var fallbackColumn = 0;
                foreach (var cell in rowElement.Elements()
                             .Where(element => element.Name.LocalName == "c"))
                {
                    var column = ReadCellColumn(cell, fallbackColumn + 1);
                    fallbackColumn = column;
                    values[column] = ReadCellValue(cell, spreadsheetNamespace, sharedStrings);
                }

                rows.Add(new WorksheetRow(rowElement, rowNumber, values));
            }

            return rows;
        }

        private static string ReadCellValue(
            XElement cell,
            XNamespace spreadsheetNamespace,
            IReadOnlyList<string> sharedStrings)
        {
            var type = (string)cell.Attribute("t");
            if (string.Equals(type, "inlineStr", StringComparison.Ordinal))
            {
                var inlineString = cell.Elements()
                    .FirstOrDefault(element => element.Name.LocalName == "is");
                return ConcatenateText(inlineString);
            }

            var value = cell.Elements()
                .FirstOrDefault(element => element.Name.LocalName == "v")?.Value ?? string.Empty;
            if (string.Equals(type, "s", StringComparison.Ordinal))
            {
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ||
                    index < 0 || index >= sharedStrings.Count)
                {
                    throw new InvalidDataException($"Invalid shared-string index: {value}");
                }

                return sharedStrings[index];
            }

            if (string.Equals(type, "b", StringComparison.Ordinal))
            {
                return value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase)
                    ? "TRUE"
                    : "FALSE";
            }

            if (string.Equals(type, "str", StringComparison.Ordinal) ||
                string.Equals(type, "d", StringComparison.Ordinal) ||
                string.Equals(type, "e", StringComparison.Ordinal) ||
                string.IsNullOrEmpty(type) ||
                string.Equals(type, "n", StringComparison.Ordinal))
            {
                return value;
            }

            var inlineFallback = cell.Elements()
                .FirstOrDefault(element => element.Name.LocalName == "is");
            return inlineFallback != null ? ConcatenateText(inlineFallback) : value;
        }

        private static IReadOnlyList<string> ReadSharedStrings(ZipArchive archive)
        {
            var entry = archive.GetEntry(SharedStringsPartPath);
            if (entry == null)
            {
                return Array.Empty<string>();
            }

            var document = LoadDocument(entry);
            if (document.Root == null)
            {
                return Array.Empty<string>();
            }

            return document.Root.Elements()
                .Where(element => element.Name.LocalName == "si")
                .Select(ConcatenateText)
                .ToArray();
        }

        private static string ConcatenateText(XElement parent)
        {
            return parent == null
                ? string.Empty
                : string.Concat(parent.DescendantsAndSelf()
                    .Where(element => element.Name.LocalName == "t")
                    .Select(element => element.Value));
        }

        private static TableHeader FindLikelyHeader(IReadOnlyList<WorksheetRow> rows)
        {
            foreach (var row in rows)
            {
                if (TryBuildContiguousValues(row, out var startColumn, out var values) &&
                    values.Count >= 2 &&
                    values.All(value => IdentifierHeader.IsMatch(value.Trim())) &&
                    values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == values.Count)
                {
                    return new TableHeader(
                        row.Element,
                        row.RowNumber,
                        startColumn,
                        values.Select(value => value.Trim()).ToArray());
                }
            }

            foreach (var row in rows)
            {
                if (TryBuildContiguousValues(row, out var startColumn, out var values) &&
                    values.Count >= 2 &&
                    values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == values.Count)
                {
                    return new TableHeader(
                        row.Element,
                        row.RowNumber,
                        startColumn,
                        values.Select(value => value.Trim()).ToArray());
                }
            }

            return null;
        }

        private static TableHeader FindExactHeader(
            IReadOnlyList<WorksheetRow> rows,
            IReadOnlyList<string> expectedHeaders)
        {
            foreach (var row in rows)
            {
                foreach (var startColumn in row.Values.Keys)
                {
                    var matches = true;
                    for (var index = 0; index < expectedHeaders.Count; index++)
                    {
                        if (!row.Values.TryGetValue(startColumn + index, out var value) ||
                            !string.Equals(
                                value.Trim(),
                                expectedHeaders[index],
                                StringComparison.OrdinalIgnoreCase))
                        {
                            matches = false;
                            break;
                        }
                    }

                    if (matches)
                    {
                        return new TableHeader(
                            row.Element,
                            row.RowNumber,
                            startColumn,
                            expectedHeaders.ToArray());
                    }
                }
            }

            return null;
        }

        private static bool TryBuildContiguousValues(
            WorksheetRow row,
            out int startColumn,
            out IReadOnlyList<string> values)
        {
            var populated = row.Values
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
                .ToArray();
            if (populated.Length == 0)
            {
                startColumn = 0;
                values = Array.Empty<string>();
                return false;
            }

            startColumn = populated[0].Key;
            var endColumn = populated[populated.Length - 1].Key;
            if (endColumn - startColumn + 1 != populated.Length)
            {
                values = Array.Empty<string>();
                return false;
            }

            values = populated.Select(pair => pair.Value).ToArray();
            return true;
        }

        private static IReadOnlyList<string> BuildHeaders(TableHeader header)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var value in header.Headers)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new InvalidDataException("A table header cell is empty.");
                }

                if (!seen.Add(value))
                {
                    throw new InvalidDataException($"Duplicate table header: {value}");
                }
            }

            return header.Headers;
        }

        private static string ResolveWorksheetPartPath(ZipArchive archive, string sheetName)
        {
            var workbook = LoadDocument(archive, WorkbookPartPath);
            var sheet = workbook.Descendants()
                .FirstOrDefault(element =>
                    element.Name.LocalName == "sheet" &&
                    string.Equals((string)element.Attribute("name"), sheetName, StringComparison.OrdinalIgnoreCase));
            if (sheet == null)
            {
                throw new InvalidDataException($"Workbook does not contain worksheet '{sheetName}'.");
            }

            var relationshipId = sheet.Attributes()
                .FirstOrDefault(attribute =>
                    attribute.Name == OfficeRelationships + "id" || attribute.Name.LocalName == "id")?.Value;
            if (string.IsNullOrEmpty(relationshipId))
            {
                throw new InvalidDataException($"Worksheet '{sheetName}' has no workbook relationship.");
            }

            var relationships = LoadDocument(archive, WorkbookRelationshipsPath);
            var relationship = relationships.Descendants()
                .FirstOrDefault(element =>
                    element.Name.LocalName == "Relationship" &&
                    string.Equals((string)element.Attribute("Id"), relationshipId, StringComparison.Ordinal));
            var target = (string)relationship?.Attribute("Target");
            if (string.IsNullOrEmpty(target))
            {
                throw new InvalidDataException(
                    $"Worksheet relationship '{relationshipId}' has no package target.");
            }

            var partPath = ResolvePartPath(WorkbookPartPath, target);
            if (archive.GetEntry(partPath) == null)
            {
                throw new InvalidDataException($"Worksheet package part is missing: {partPath}");
            }

            return partPath;
        }

        private static void UpdateRelatedTables(
            ZipArchive archive,
            string worksheetPartPath,
            XDocument worksheet,
            IReadOnlyList<string> headers,
            int startColumn,
            int headerRow,
            int lastRow)
        {
            var tableParts = worksheet.Descendants()
                .Where(element => element.Name.LocalName == "tablePart")
                .ToArray();
            if (tableParts.Length == 0)
            {
                return;
            }

            var relationshipsPartPath = GetRelationshipsPartPath(worksheetPartPath);
            var relationshipsEntry = archive.GetEntry(relationshipsPartPath);
            if (relationshipsEntry == null)
            {
                return;
            }

            var relationships = LoadDocument(relationshipsEntry);
            foreach (var tablePart in tableParts)
            {
                var relationshipId = tablePart.Attributes()
                    .FirstOrDefault(attribute => attribute.Name.LocalName == "id")?.Value;
                if (string.IsNullOrEmpty(relationshipId))
                {
                    continue;
                }

                var relationship = relationships.Descendants()
                    .FirstOrDefault(element =>
                        element.Name.LocalName == "Relationship" &&
                        string.Equals((string)element.Attribute("Id"), relationshipId, StringComparison.Ordinal));
                var target = (string)relationship?.Attribute("Target");
                if (string.IsNullOrEmpty(target))
                {
                    continue;
                }

                var tablePath = ResolvePartPath(worksheetPartPath, target);
                var tableEntry = archive.GetEntry(tablePath);
                if (tableEntry == null)
                {
                    continue;
                }

                var table = LoadDocument(tableEntry);
                var tableRoot = table.Root;
                if (tableRoot == null ||
                    !TryParseRange((string)tableRoot.Attribute("ref"), out var tableRange) ||
                    tableRange.StartColumn != startColumn ||
                    tableRange.StartRow != headerRow)
                {
                    continue;
                }

                var tableNamespace = tableRoot.Name.Namespace;
                var tableReference = ToRangeReference(
                    startColumn,
                    headerRow,
                    startColumn + headers.Count - 1,
                    lastRow);
                tableRoot.SetAttributeValue("ref", tableReference);
                var autoFilter = tableRoot.Elements()
                    .FirstOrDefault(element => element.Name.LocalName == "autoFilter");
                autoFilter?.SetAttributeValue("ref", tableReference);

                var tableColumns = tableRoot.Elements()
                    .FirstOrDefault(element => element.Name.LocalName == "tableColumns");
                if (tableColumns != null)
                {
                    var columnElements = tableColumns.Elements()
                        .Where(element => element.Name.LocalName == "tableColumn")
                        .ToArray();
                    if (columnElements.Length == headers.Count)
                    {
                        for (var index = 0; index < columnElements.Length; index++)
                        {
                            columnElements[index].SetAttributeValue("name", headers[index]);
                        }

                        tableColumns.SetAttributeValue("count", headers.Count);
                    }
                }

                RewriteEntry(archive, tablePath, table);
            }
        }

        private static void UpdateWorksheetAutoFilter(
            XDocument worksheet,
            int startColumn,
            int headerRow,
            int columnCount,
            int lastRow)
        {
            var autoFilter = worksheet.Descendants()
                .FirstOrDefault(element => element.Name.LocalName == "autoFilter");
            if (autoFilter == null ||
                !TryParseRange((string)autoFilter.Attribute("ref"), out var range) ||
                range.StartColumn != startColumn ||
                range.StartRow != headerRow)
            {
                return;
            }

            autoFilter.SetAttributeValue(
                "ref",
                ToRangeReference(startColumn, headerRow, startColumn + columnCount - 1, lastRow));
        }

        private static void UpdateWorksheetDimension(XDocument worksheet, XNamespace spreadsheetNamespace)
        {
            var root = worksheet.Root;
            if (root == null)
            {
                return;
            }

            var cells = root.Descendants()
                .Where(element => element.Name.LocalName == "c")
                .Select(element =>
                {
                    var reference = (string)element.Attribute("r");
                    return TryParseCellReference(reference, out var column, out var row)
                        ? new CellAddress(column, row)
                        : null;
                })
                .Where(address => address != null)
                .ToArray();
            if (cells.Length == 0)
            {
                return;
            }

            var referenceValue = ToRangeReference(
                cells.Min(cell => cell.Column),
                cells.Min(cell => cell.Row),
                cells.Max(cell => cell.Column),
                cells.Max(cell => cell.Row));
            var dimension = root.Elements()
                .FirstOrDefault(element => element.Name.LocalName == "dimension");
            dimension?.SetAttributeValue("ref", referenceValue);
        }

        private static void UpdateRowSpan(XElement row, int startColumn, int columnCount)
        {
            if (row.Attribute("spans") != null)
            {
                row.SetAttributeValue("spans", $"{startColumn}:{startColumn + columnCount - 1}");
            }
        }

        private static bool HasCellInRange(XElement row, int startColumn, int columnCount)
        {
            var endColumn = startColumn + columnCount - 1;
            return row.Elements()
                .Where(element => element.Name.LocalName == "c")
                .Select(cell => ReadCellColumn(cell, 0))
                .Any(column => column >= startColumn && column <= endColumn);
        }

        private static XElement GetOrCreateCell(
            XElement row,
            XNamespace spreadsheetNamespace,
            int column,
            int rowNumber)
        {
            var existing = FindCell(row, column);
            if (existing != null)
            {
                return existing;
            }

            var cell = new XElement(spreadsheetNamespace + "c");
            cell.SetAttributeValue("r", ToCellReference(column, rowNumber));
            var nextCell = row.Elements()
                .Where(element => element.Name.LocalName == "c")
                .FirstOrDefault(element => ReadCellColumn(element, int.MaxValue) > column);
            if (nextCell != null)
            {
                nextCell.AddBeforeSelf(cell);
            }
            else
            {
                row.Add(cell);
            }

            return cell;
        }

        private static XElement FindCell(XElement row, int column)
        {
            return row.Elements()
                .Where(element => element.Name.LocalName == "c")
                .FirstOrDefault(element => ReadCellColumn(element, 0) == column);
        }

        private static int ReadRowNumber(XElement row, int fallback)
        {
            return int.TryParse(
                (string)row.Attribute("r"),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var rowNumber)
                ? rowNumber
                : fallback;
        }

        private static int ReadCellColumn(XElement cell, int fallback)
        {
            var reference = (string)cell.Attribute("r");
            return TryParseCellReference(reference, out var column, out _) ? column : fallback;
        }

        private static bool TryParseRange(string reference, out CellRange range)
        {
            range = null;
            if (string.IsNullOrWhiteSpace(reference))
            {
                return false;
            }

            var parts = reference.Replace("$", string.Empty).Split(':');
            if (parts.Length != 2 ||
                !TryParseCellReference(parts[0], out var startColumn, out var startRow) ||
                !TryParseCellReference(parts[1], out var endColumn, out var endRow))
            {
                return false;
            }

            range = new CellRange(startColumn, startRow, endColumn, endRow);
            return true;
        }

        private static bool TryParseCellReference(string reference, out int column, out int row)
        {
            column = 0;
            row = 0;
            if (string.IsNullOrWhiteSpace(reference))
            {
                return false;
            }

            var index = 0;
            while (index < reference.Length && char.IsLetter(reference[index]))
            {
                column = checked(column * 26 +
                    (char.ToUpperInvariant(reference[index]) - 'A' + 1));
                index++;
            }

            return column > 0 && index < reference.Length &&
                int.TryParse(
                    reference.Substring(index),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out row) &&
                row > 0;
        }

        private static string ToCellReference(int column, int row)
        {
            if (column < 1 || row < 1)
            {
                throw new ArgumentOutOfRangeException(
                    $"Invalid worksheet address: column={column}, row={row}");
            }

            var letters = new StringBuilder();
            var remaining = column;
            while (remaining > 0)
            {
                remaining--;
                letters.Insert(0, (char)('A' + remaining % 26));
                remaining /= 26;
            }

            return letters.Append(row.ToString(CultureInfo.InvariantCulture)).ToString();
        }

        private static string ToRangeReference(
            int startColumn,
            int startRow,
            int endColumn,
            int endRow)
        {
            return $"{ToCellReference(startColumn, startRow)}:{ToCellReference(endColumn, Math.Max(startRow, endRow))}";
        }

        private static string GetRelationshipsPartPath(string sourcePartPath)
        {
            var normalized = sourcePartPath.Replace('\\', '/');
            var separator = normalized.LastIndexOf('/');
            var directory = separator >= 0 ? normalized.Substring(0, separator) : string.Empty;
            var fileName = separator >= 0 ? normalized.Substring(separator + 1) : normalized;
            return string.IsNullOrEmpty(directory)
                ? $"_rels/{fileName}.rels"
                : $"{directory}/_rels/{fileName}.rels";
        }

        private static string ResolvePartPath(string sourcePartPath, string target)
        {
            var decodedTarget = Uri.UnescapeDataString(target).Replace('\\', '/');
            var combined = decodedTarget.StartsWith("/", StringComparison.Ordinal)
                ? decodedTarget.TrimStart('/')
                : CombinePackagePath(sourcePartPath, decodedTarget);
            var segments = new List<string>();
            foreach (var segment in combined.Split('/'))
            {
                if (string.IsNullOrEmpty(segment) || segment == ".")
                {
                    continue;
                }

                if (segment == "..")
                {
                    if (segments.Count == 0)
                    {
                        throw new InvalidDataException($"Package relationship escapes its root: {target}");
                    }

                    segments.RemoveAt(segments.Count - 1);
                    continue;
                }

                segments.Add(segment);
            }

            return string.Join("/", segments);
        }

        private static string CombinePackagePath(string sourcePartPath, string target)
        {
            var source = sourcePartPath.Replace('\\', '/');
            var separator = source.LastIndexOf('/');
            return separator < 0 ? target : source.Substring(0, separator + 1) + target;
        }

        private static XDocument LoadDocument(ZipArchive archive, string partPath)
        {
            var entry = archive.GetEntry(partPath) ??
                throw new InvalidDataException($"Workbook package part is missing: {partPath}");
            return LoadDocument(entry);
        }

        private static XDocument LoadDocument(ZipArchiveEntry entry)
        {
            using var stream = entry.Open();
            return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
        }

        private static void RewriteEntry(ZipArchive archive, string partPath, XDocument document)
        {
            archive.GetEntry(partPath)?.Delete();
            var entry = archive.CreateEntry(partPath, CompressionLevel.Optimal);
            using var stream = entry.Open();
            using var writer = XmlWriter.Create(
                stream,
                new XmlWriterSettings
                {
                    Encoding = new UTF8Encoding(false),
                    Indent = false,
                    OmitXmlDeclaration = document.Declaration == null,
                    CloseOutput = false
                });
            document.Save(writer);
        }

        private static string ValidateWorkbookPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Workbook path is required.", nameof(path));
            }

            var fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("Workbook file does not exist.", fullPath);
            }

            return fullPath;
        }

        private static void ValidateSheetName(string sheetName)
        {
            if (string.IsNullOrWhiteSpace(sheetName))
            {
                throw new ArgumentException("Worksheet name is required.", nameof(sheetName));
            }
        }

        private static void TryDeleteTemporaryFile(string temporaryPath)
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch
            {
                // Never mask the original workbook/lock exception with cleanup noise.
            }
        }

        private sealed class PreparedTable
        {
            public PreparedTable(
                string sheetName,
                IReadOnlyList<string> headers,
                IReadOnlyList<IReadOnlyList<object>> rows)
            {
                SheetName = sheetName;
                Headers = headers;
                Rows = rows;
            }

            public string SheetName { get; }
            public IReadOnlyList<string> Headers { get; }
            public IReadOnlyList<IReadOnlyList<object>> Rows { get; }
        }

        private sealed class WorksheetRow
        {
            public WorksheetRow(
                XElement element,
                int rowNumber,
                SortedDictionary<int, string> values)
            {
                Element = element;
                RowNumber = rowNumber;
                Values = values;
            }

            public XElement Element { get; }
            public int RowNumber { get; }
            public SortedDictionary<int, string> Values { get; }
        }

        private sealed class TableHeader
        {
            public TableHeader(XElement element, int rowNumber, int startColumn, string[] headers)
            {
                Element = element;
                RowNumber = rowNumber;
                StartColumn = startColumn;
                Headers = headers;
            }

            public XElement Element { get; }
            public int RowNumber { get; }
            public int StartColumn { get; }
            public IReadOnlyList<string> Headers { get; }
        }

        private sealed class CellAddress
        {
            public CellAddress(int column, int row)
            {
                Column = column;
                Row = row;
            }

            public int Column { get; }
            public int Row { get; }
        }

        private sealed class CellRange
        {
            public CellRange(int startColumn, int startRow, int endColumn, int endRow)
            {
                StartColumn = startColumn;
                StartRow = startRow;
                EndColumn = endColumn;
                EndRow = endRow;
            }

            public int StartColumn { get; }
            public int StartRow { get; }
            public int EndColumn { get; }
            public int EndRow { get; }
        }
    }
}
