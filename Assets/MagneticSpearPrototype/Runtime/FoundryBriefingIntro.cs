using System;
using System.Collections.Generic;
using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>Interactive opening, using the approved art and original player sprites.</summary>
    [DisallowMultipleComponent]
    public sealed class FoundryBriefingIntro : MonoBehaviour
    {
        public const float SkipHoldDuration = 5f;
        private const float Width = 1671f, Height = 941f;
        [Serializable] public sealed class Page { public string kind, speaker, text; }
        [Serializable] private sealed class Sequence { public Page[] pages; }
        private MagneticGameManager manager;
        private Texture2D cabin, robot, controls, surfaces, bubbleBody, bubbleTail;
        private Font pixelFont;
        private Sprite[] playerFrames;
        private Page[] pages;
        private GUIStyle dialogueStyle, skipStyle, hintStyle;
        private int beginFrame, layoutPage = -1;
        private float pageAge, animationAge, skipHeld;
        private bool played;
        private string[] wrappedLines;
        private Rect bubbleRect;
        private float tailX;
#if UNITY_EDITOR
        // Drives the real hold timer in Play-mode acceptance checks; absent from builds.
        public bool? EditorEscapeHeld { private get; set; }
#endif

        public bool IsActive { get; private set; }
        public bool HasPlayed => played;
        public int PageIndex { get; private set; }
        public int PageCount => pages?.Length ?? 0;
        public float SkipProgress => Mathf.Clamp01(skipHeld / SkipHoldDuration);
        public Page CurrentPage => pages != null && PageIndex < pages.Length ? pages[PageIndex] : null;
        public bool ShowingControls => CurrentPage?.kind == "controls";
        public bool ShowingSurfaces => CurrentPage?.kind == "surfaces";
        public string CurrentText => CurrentPage?.speaker == "player" ? "..." : CurrentPage?.text ?? "";
        public string CompletionReason { get; private set; }
        public bool AssetsReady => cabin && robot && controls && surfaces && bubbleBody && bubbleTail && pixelFont &&
            playerFrames != null && playerFrames.Length == 4 && Array.TrueForAll(playerFrames, s => s) && PageCount > 0;

        public void Initialize(MagneticGameManager owner)
        {
            manager = owner;
            cabin = Resources.Load<Texture2D>("FoundryIntro/Cabin");
            robot = Resources.Load<Texture2D>("FoundryIntro/Robot");
            controls = Resources.Load<Texture2D>("FoundryIntro/Controls");
            surfaces = Resources.Load<Texture2D>("FoundryIntro/Surfaces");
            bubbleBody = Resources.Load<Texture2D>("FoundryIntro/BubbleBody");
            bubbleTail = Resources.Load<Texture2D>("FoundryIntro/BubbleTail");
            pixelFont = Resources.Load<Font>("FoundryIntro/PixelFont");
            var source = Resources.LoadAll<Sprite>("ReviewedUnarmed/idle");
            playerFrames = new Sprite[4];
            for (int i = 0; i < 4; i++)
                playerFrames[i] = Array.Find(source, s => s.name == $"unarmed_idle_{i:00}");
            var data = Resources.Load<TextAsset>("FoundryIntro/Dialogue");
            try { pages = data ? JsonUtility.FromJson<Sequence>(data.text)?.pages : null; }
            catch (Exception ex) { Debug.LogError("Could not read intro dialogue: " + ex.Message, this); }
            if (pages != null) pages = Array.FindAll(pages, p => p != null &&
                (p.kind == "controls" || p.kind == "surfaces" || (p.kind == "dialogue" && !string.IsNullOrWhiteSpace(p.text))));
            manager.SetBriefingIntro(this);
        }

        public bool TryBegin()
        {
            if (!isActiveAndEnabled || played) return false;
            if (!AssetsReady) { Debug.LogError("Intro assets missing; continuing to helicopter arrival.", this); return false; }
            played = IsActive = true;
            PageIndex = 0;
            layoutPage = -1;
            skipHeld = pageAge = animationAge = 0f;
            CompletionReason = null;
            beginFrame = Time.frameCount;
            manager.Player.SetInputEnabled(false);
            Time.timeScale = 0f;
            return true;
        }

        private void Update()
        {
            if (!IsActive || Time.frameCount <= beginFrame) return;
            // Do not inherit the click that selected New Game.
            bool escapeHeld = Input.GetKey(KeyCode.Escape);
            bool checkFocus = true;
#if UNITY_EDITOR
            if (EditorEscapeHeld.HasValue) { escapeHeld = EditorEscapeHeld.Value; checkFocus = false; }
#endif
            if (checkFocus && !Application.isFocused) { skipHeld = 0f; return; }
            ProcessInput(Input.GetMouseButtonDown(0), escapeHeld, Time.unscaledDeltaTime);
        }

        // Production input entry point; acceptance checks use the same transitions and clock.
        public void ProcessInput(bool advance, bool escapeHeld, float unscaledDelta)
        {
            if (!IsActive) return;
            float delta = Mathf.Max(0f, unscaledDelta);
            pageAge += delta;
            animationAge += delta;
            skipHeld = escapeHeld ? Mathf.Min(SkipHoldDuration, skipHeld + delta) : 0f;
            if (skipHeld >= SkipHoldDuration) { Finish("skipped"); return; }
            if (advance && !escapeHeld) Advance();
        }

        public void Advance()
        {
            if (!IsActive) return;
            if (PageIndex + 1 >= PageCount) { Finish("completed"); return; }
            PageIndex++;
            pageAge = 0f;
            layoutPage = -1;
        }

        private void Finish(string reason)
        {
            if (!IsActive) return;
            CompletionReason = reason;
            IsActive = false;
            skipHeld = 0f;
            Time.timeScale = 1f;
            manager.FinishBriefingIntro();
        }

        public void Cancel()
        {
            if (!IsActive) return;
            CompletionReason = "cancelled";
            IsActive = false;
            skipHeld = 0f;
            Time.timeScale = 1f;
        }

        private void OnApplicationFocus(bool focused) { if (!focused) skipHeld = 0f; }
        private void OnDisable()
        {
            if (!IsActive) return;
            Cancel();
            if (manager && manager.gameObject.activeInHierarchy) manager.FinishBriefingIntro();
        }

        private void EnsureStyles()
        {
            if (dialogueStyle != null) return;
            dialogueStyle = Style(48, new Color32(8,8,8,255));
            skipStyle = Style(64, Color.white);
            hintStyle = Style(24, new Color32(185,190,193,255));
        }

        private GUIStyle Style(int size, Color color)
        {
            var style = new GUIStyle { font = pixelFont, fontSize = size, richText = false,
                alignment = TextAnchor.UpperLeft, padding = new RectOffset(0,0,0,0),
                margin = new RectOffset(0,0,0,0), clipping = TextClipping.Clip };
            style.normal.textColor = color;
            return style;
        }

        private void OnGUI()
        {
            if (!IsActive || !AssetsReady) return;
            EnsureStyles();
            var matrix = GUI.matrix;
            var color = GUI.color;
            int depth = GUI.depth;
            try
            {
                GUI.depth = -2000;
                GUI.matrix = Matrix4x4.identity;
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height), Texture2D.blackTexture);
                var viewport = PrototypeCamera2D.GetPresentationRect();
                GUI.matrix = Matrix4x4.TRS(new Vector3(viewport.x,viewport.y,0), Quaternion.identity,
                    new Vector3(viewport.width/Width,viewport.height/Height,1));
                if (ShowingControls || ShowingSurfaces)
                {
                    Texture2D guide = ShowingSurfaces ? surfaces : controls;
                    GUI.DrawTexture(Fit(guide,new Rect(70,24,Width-140,Height-145)), guide, ScaleMode.StretchToFill);
                }
                else
                {
                    float bob = Mathf.Round(Mathf.Sin(animationAge*17));
                    GUI.DrawTexture(new Rect(0,bob,Width,Height),cabin);
                    GUI.DrawTexture(new Rect(560,456+bob,robot.width*264f/robot.height,264),robot);
                    DrawPlayer(bob);
                    DrawDialogue();
                }
                GUI.Label(new Rect(48,Height-63,600,40),"클릭하여 계속",hintStyle);
                DrawSkip();
            }
            finally { GUI.matrix = matrix; GUI.color = color; GUI.depth = depth; }
        }

        private static Rect Fit(Texture texture, Rect available)
        {
            float scale = Mathf.Min(available.width/texture.width, available.height/texture.height);
            var size = new Vector2(texture.width*scale,texture.height*scale);
            return new Rect(available.center-size*.5f,size);
        }

        private void DrawPlayer(float bob)
        {
            var sprite = playerFrames[(int)(animationAge/.22f)%playerFrames.Length];
            var pixels = sprite.textureRect;
            float w = pixels.width*1.25f, h = pixels.height*1.25f;
            var rect = new Rect(1035-(pixels.width-sprite.pivot.x)*1.25f,720-h+bob,w,h);
            var uv = new Rect(pixels.xMax/sprite.texture.width,pixels.y/sprite.texture.height,
                -pixels.width/sprite.texture.width,pixels.height/sprite.texture.height);
            GUI.DrawTextureWithTexCoords(rect,sprite.texture,uv,true);
        }

        private void PrepareLayout()
        {
            if (layoutPage == PageIndex) return;
            var lines = new List<string>();
            foreach (var paragraph in CurrentText.Replace("\r","").Split('\n'))
            {
                string rest = paragraph;
                while (Measure(rest) > 930)
                {
                    int end = 1;
                    while (end < rest.Length && Measure(rest.Substring(0,end+1)) <= 930) end++;
                    int space = rest.LastIndexOf(' ',end-1,end);
                    if (space > 0) end = space;
                    lines.Add(rest.Substring(0,end));
                    rest = rest.Substring(end).TrimStart();
                }
                lines.Add(rest);
            }
            wrappedLines = lines.ToArray();
            float longest = 0;
            foreach (string line in wrappedLines) longest = Mathf.Max(longest,Measure(line));
            float width = Mathf.Clamp(Mathf.Ceil(longest/3)*3+102,168,1032);
            float bodyHeight = 102+60*(wrappedLines.Length-1);
            float anchor = CurrentPage.speaker == "player" ? 1035 : 639;
            float offset = Mathf.Min(339,Mathf.Floor(width/6)*3);
            bubbleRect = new Rect(Mathf.Clamp(anchor-offset,24,Width-width-24),441-bodyHeight-42,width,bodyHeight);
            tailX = anchor;
            layoutPage = PageIndex;
        }

        private float Measure(string text) => dialogueStyle.CalcSize(new GUIContent(text)).x;

        private void DrawDialogue()
        {
            PrepareLayout();
            DrawNineSlice(bubbleBody,bubbleRect,24);
            GUI.DrawTexture(new Rect(tailX-27,bubbleRect.yMax-27,57,69),bubbleTail);
            int visible = CurrentPage.speaker == "player" ? CurrentText.Length : Mathf.FloorToInt(pageAge*30);
            int cursor = 0;
            for (int i = 0; i < wrappedLines.Length; i++)
            {
                string line = wrappedLines[i];
                int start = CurrentText.IndexOf(line,cursor,StringComparison.Ordinal);
                if (start < 0) start = cursor;
                int count = Mathf.Clamp(visible-start,0,line.Length);
                string shown = line.Substring(0,count);
                var rect = new Rect(bubbleRect.x+39,bubbleRect.y+24+i*60,bubbleRect.width-78,60);
                dialogueStyle.normal.textColor = new Color32(190,190,190,255);
                GUI.Label(new Rect(rect.x,rect.y+3,rect.width,rect.height),shown,dialogueStyle);
                dialogueStyle.normal.textColor = new Color32(8,8,8,255);
                GUI.Label(rect,shown,dialogueStyle);
                cursor = start+line.Length;
            }
        }

        private static void DrawNineSlice(Texture texture, Rect target, float border)
        {
            float[] dx = {target.x,target.x+border,target.xMax-border,target.xMax};
            float[] dy = {target.y,target.y+border,target.yMax-border,target.yMax};
            float[] sx = {0,border/texture.width,1-border/texture.width,1};
            float[] sy = {1,1-border/texture.height,border/texture.height,0};
            for (int y=0;y<3;y++) for (int x=0;x<3;x++)
                GUI.DrawTextureWithTexCoords(new Rect(dx[x],dy[y],dx[x+1]-dx[x],dy[y+1]-dy[y]),texture,
                    new Rect(sx[x],sy[y+1],sx[x+1]-sx[x],sy[y]-sy[y+1]),true);
        }

        private void DrawSkip()
        {
            const string label = "SKIP";
            float width = skipStyle.CalcSize(new GUIContent(label)).x;
            var rect = new Rect(Width-48-width,Height-118,width,80);
            skipStyle.normal.textColor = new Color32(83,90,94,255);
            GUI.Label(rect,label,skipStyle);
            if (SkipProgress > 0)
            {
                // Clip the bright glyphs themselves, rather than drawing a separate progress bar.
                GUI.BeginGroup(new Rect(rect.x,rect.y,rect.width*SkipProgress,rect.height));
                skipStyle.normal.textColor = new Color32(250,250,245,255);
                GUI.Label(new Rect(0,0,rect.width,rect.height),label,skipStyle);
                GUI.EndGroup();
            }
            GUI.Label(new Rect(Width-48-216,Height-48,216,36),"ESC 길게 · 5초",hintStyle);
        }
    }
}
