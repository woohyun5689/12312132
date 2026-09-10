using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Unity.Pipeline.Commands;

namespace MagneticSpearPrototype.Editor
{
    /// <summary>Measures actual editor Play entry across optional domain reloads without saving the scene.</summary>
    [InitializeOnLoad]
    public static class FoundryPlayEntryTiming
    {
        private const string Prefix = "Foundry.PlayEntryTiming.";
        private const string ReportPath = "output/PlayEntry_20260910/timings.jsonl";

        [Serializable]
        private sealed class Sample
        {
            public string label, utc, reloadOptions;
            public double enteredPlaySeconds;
        }

        static FoundryPlayEntryTiming()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [CliCommand("foundry_play_entry_measure", "Measure Play entry without saving or reopening the active scene. Read results with foundry_play_entry_timing_status and stop Play normally.")]
        public static object Measure(string label = "sample")
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Stop Play and finish compilation before measuring.");
            SessionState.SetString(Prefix + "Label", label);
            SessionState.SetString(Prefix + "Options", EditorSettings.enterPlayModeOptionsEnabled
                ? EditorSettings.enterPlayModeOptions.ToString() : "ReloadDomainAndScene");
            SessionState.SetString(Prefix + "Start", DateTime.UtcNow.Ticks.ToString());
            EditorApplication.isPlaying = true;
            return new { started = true, label, reportPath = Path.GetFullPath(ReportPath) };
        }

        [CliCommand("foundry_play_entry_timing_status", "Read completed Play entry timing samples.")]
        public static object Status()
        {
            return new { pending = SessionState.GetString(Prefix + "Start", "") != "",
                reportPath = Path.GetFullPath(ReportPath),
                samples = File.Exists(ReportPath) ? File.ReadAllLines(ReportPath) : Array.Empty<string>() };
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            string start = SessionState.GetString(Prefix + "Start", "");
            if (string.IsNullOrEmpty(start)) return;
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.EraseString(Prefix + "Start");
                return;
            }
            if (state != PlayModeStateChange.EnteredPlayMode || !long.TryParse(start, out long ticks)) return;
            var sample = new Sample { label = SessionState.GetString(Prefix + "Label", "sample"),
                utc = DateTime.UtcNow.ToString("O"), reloadOptions = SessionState.GetString(Prefix + "Options", ""),
                enteredPlaySeconds = (DateTime.UtcNow.Ticks - ticks) / (double)TimeSpan.TicksPerSecond };
            SessionState.EraseString(Prefix + "Start");
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.AppendAllText(ReportPath, JsonUtility.ToJson(sample) + Environment.NewLine);
            Debug.Log($"[Foundry Play entry] {sample.label}: {sample.enteredPlaySeconds:F3}s ({sample.reloadOptions})");
        }
    }
}
