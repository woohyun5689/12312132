using System;
using UnityEngine;

namespace MagneticSpearPrototype
{
    // The approved art supplies frames and headings; changing game data is rendered live.
    public sealed class IpolsDialogView : IDisposable
    {
        public enum Window { Settings, Pause, Results }
        public static readonly Rect Canvas = new(145, 30, 990, 660);
        public static readonly Rect VolumeRect = new(240, 392, 1058, 78);
        public static readonly Rect MusicVolumeRect = new(240, 520, 1058, 64);
        public static readonly Rect ScreenModeRect = new(244, 615, 1048, 90);
        public static readonly Rect BackRect = new(244, 735, 1048, 81);
        public static readonly Rect PauseSettingsRect = new(244, 735, 1048, 81);
        public static readonly Rect ResumeRect = new(244, 410, 1048, 116);
        public static readonly Rect RetryRect = new(244, 576, 1048, 122);
        public static readonly Rect ReplayRect = new(244, 715, 1048, 110);

        private static readonly Color Accent = new(1f, 39f / 255f, 39f / 255f);
        private readonly Texture2D panel = Resources.Load<Texture2D>("IpolsDialogs/Panel");
        private readonly Texture2D resultsPanel = Resources.Load<Texture2D>("IpolsDialogs/ResultsPanel");
        private readonly Texture2D settings = Resources.Load<Texture2D>("IpolsDialogs/SettingsUI");
        private readonly Texture2D pause = Resources.Load<Texture2D>("IpolsDialogs/PauseUI");
        private readonly Texture2D results = Resources.Load<Texture2D>("IpolsDialogs/ResultsUI");
        private Font font, clockFont;
        private GUIStyle label;
        private Matrix4x4 savedMatrix;
        private Color savedColor;

        public bool AssetsReady => panel && resultsPanel && settings && pause && results;

        public void Begin(Window window)
        {
            savedMatrix = GUI.matrix;
            savedColor = GUI.color;
            GUI.color = Color.white;
            Fill(new Rect(0, 0, 1280, 720), new Color(.002f, .008f, .018f, .68f));
            GUI.matrix = savedMatrix * Matrix4x4.TRS(new Vector3(Canvas.x, Canvas.y, 0),
                Quaternion.identity, new Vector3(Canvas.width / 1536f, Canvas.height / 1024f, 1));
            var background = window == Window.Results ? resultsPanel : panel;
            if (background) GUI.DrawTexture(new Rect(0, 0, 1536, 1024), background);
            else Fill(new Rect(94, 89, 1348, 826), new Color(.02f, .04f, .075f));
            EnsureStyle();
            switch (window)
            {
                case Window.Settings:
                    Art(settings, new Rect(637, 100, 263, 144), new Rect(637, 100, 263, 144));
                    break;
                case Window.Pause:
                    Art(pause, new Rect(565, 103, 408, 137), new Rect(565, 103, 408, 137));
                    break;
                case Window.Results:
                    Art(results, new Rect(399, 100, 730, 148), new Rect(466, 112, 604, 122));
                    break;
            }
        }

        public void End()
        {
            GUI.matrix = savedMatrix;
            GUI.color = savedColor;
        }

        public void Text(Rect rect, string text, int size = 40, Color? color = null,
            TextAnchor alignment = TextAnchor.MiddleCenter, bool clock = false)
        {
            EnsureStyle();
            label.font = clock ? clockFont : font;
            label.fontSize = size;
            label.alignment = alignment;
            while (label.fontSize > 20 && label.CalcSize(new GUIContent(text)).x > rect.width)
                label.fontSize--;
            label.normal.textColor = clock ? new Color(.68f, .025f, .04f) : new Color(.005f, .009f, .02f);
            var shadow = rect; shadow.position += new Vector2(2, 3);
            GUI.Label(shadow, text, label);
            label.normal.textColor = color ?? new Color(.91f, .95f, 1f);
            GUI.Label(rect, text, label);
        }

        public bool Button(Rect rect, string text, bool selected, string key = null, bool enabled = true)
        {
            var previousColor = GUI.color;
            if (!enabled) GUI.color *= new Color(.56f, .59f, .65f, 1);
            ButtonFrame(rect, selected && enabled);
            if (selected && enabled)
                Art(pause, new Rect(548, 440, 76, 58), new Rect(rect.x + 32, rect.center.y - 26, 68, 52));
            float keyWidth = key == "Backspace" ? 190 : key == "Enter" ? 145 : key == "Esc" ? 103 : 0;
            var textRect = new Rect(rect.x + 116, rect.y, rect.width - 152 - keyWidth, rect.height);
            Text(textRect, text, 43);
            if (keyWidth > 0)
            {
                var keyRect = new Rect(rect.xMax - keyWidth - 38, rect.center.y - 31, keyWidth, 62);
                if (key == "Esc") Art(pause, new Rect(1142, 435, 105, 66), keyRect);
                else if (key == "Backspace") Art(pause, new Rect(1060, 608, 196, 63), keyRect);
                else Art(results, new Rect(1117, 755, 151, 77), keyRect);
            }
            GUI.color = previousColor;
            return enabled && GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        public float Slider(float value, bool selected)
            => Slider(value, selected, VolumeRect, "Ipols.DialogVolume");

        public float Slider(float value, bool selected, Rect rect, string controlName)
        {
            int id = GUIUtility.GetControlID(controlName.GetHashCode(), FocusType.Passive, rect);
            var ev = Event.current;
            float start = rect.x + 31, end = rect.xMax - 35;
            if (ev.type == EventType.MouseDown && ev.button == 0 && rect.Contains(ev.mousePosition))
            {
                GUIUtility.hotControl = id;
                value = Mathf.InverseLerp(start, end, ev.mousePosition.x);
                ev.Use();
            }
            else if (ev.type == EventType.MouseDrag && GUIUtility.hotControl == id)
            {
                value = Mathf.InverseLerp(start, end, ev.mousePosition.x);
                ev.Use();
            }
            else if (ev.type == EventType.MouseUp && ev.button == 0 && GUIUtility.hotControl == id)
            {
                value = Mathf.InverseLerp(start, end, ev.mousePosition.x);
                GUIUtility.hotControl = 0;
                ev.Use();
            }
            ButtonFrame(new Rect(rect.x, rect.y + 3, rect.width - 1, rect.height - 8), selected);
            float thumb = Mathf.Lerp(start, end, Mathf.Clamp01(value));
            if (thumb > start)
                Art(settings, new Rect(290, 420, 900, 23), new Rect(start, rect.center.y - 11, thumb - start, 23));
            Art(settings, new Rect(1243, 393, 57, 76), new Rect(thumb - 28, rect.y + 1, 57, rect.height - 2));
            return Mathf.Clamp01(value);
        }

        public void Record(string elapsed)
        {
            Text(new Rect(350, 291, 836, 68), "완주 기록", 44);
            Fill(new Rect(551, 519, 434, 4), Accent);
            Text(new Rect(350, 370, 836, 155), elapsed, 130, clock: true);
        }

        // Screen-space hit testing uses the same letterboxed canvas as rendering.
        public static Rect ScreenRect(Rect artRect)
        {
            var viewport = PrototypeCamera2D.GetPresentationRect();
            float scale = viewport.width / 1280f;
            return new Rect(viewport.x + (Canvas.x + artRect.x * Canvas.width / 1536f) * scale,
                viewport.y + (Canvas.y + artRect.y * Canvas.height / 1024f) * scale,
                artRect.width * Canvas.width / 1536f * scale, artRect.height * Canvas.height / 1024f * scale);
        }

        private void ButtonFrame(Rect target, bool selected)
        {
            // Slice only the border; the center sample contains no baked label, cursor or keycap.
            Rect source = selected ? new Rect(241, 409, 1054, 116) : new Rect(243, 575, 1047, 122);
            const float edge = 22;
            Art(pause, new Rect(302, 443, 8, 8), target);
            for (int row = 0; row < 3; row++)
            for (int col = 0; col < 3; col++)
            {
                if (row == 1 && col == 1) continue;
                float sx = col == 0 ? source.x : col == 1 ? source.x + edge : source.xMax - edge;
                float sy = row == 0 ? source.y : row == 1 ? source.y + edge : source.yMax - edge;
                float sw = col == 1 ? source.width - edge * 2 : edge;
                float sh = row == 1 ? source.height - edge * 2 : edge;
                float tx = col == 0 ? target.x : col == 1 ? target.x + edge : target.xMax - edge;
                float ty = row == 0 ? target.y : row == 1 ? target.y + edge : target.yMax - edge;
                Art(pause, new Rect(sx, sy, sw, sh), new Rect(tx, ty,
                    col == 1 ? target.width - edge * 2 : edge, row == 1 ? target.height - edge * 2 : edge));
            }
        }

        private static void Art(Texture2D texture, Rect source, Rect target)
        {
            if (!texture) return;
            var uv = new Rect(source.x / texture.width, 1f - source.yMax / texture.height,
                source.width / texture.width, source.height / texture.height);
            GUI.DrawTextureWithTexCoords(target, texture, uv, true);
        }

        private static void Fill(Rect rect, Color color)
        {
            var previous = GUI.color;
            GUI.color *= color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private void EnsureStyle()
        {
            if (label != null) return;
            font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Noto Sans CJK KR", "Arial" }, 44);
            clockFont = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Courier New" }, 130);
            label = new GUIStyle(GUI.skin.label) { font = font, fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter, wordWrap = false, padding = new RectOffset(), margin = new RectOffset() };
        }

        public void Dispose()
        {
            if (font) UnityEngine.Object.Destroy(font);
            if (clockFont) UnityEngine.Object.Destroy(clockFont);
        }
    }
}
