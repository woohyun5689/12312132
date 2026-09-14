using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>The approved blue city / red UI, independent of the gameplay pixel buffer.</summary>
    [DisallowMultipleComponent]
    public sealed class IpolsTitleScreen : MonoBehaviour
    {
        public const string VolumePreference = "Ipols.MasterVolume";
        private static readonly Color Accent = new(1f, 39f / 255f, 39f / 255f);
        private static readonly Rect[] LabelSources =
        {
            new(438, 331, 412, 156), new(386, 536, 462, 143),
            new(486, 700, 250, 140), new(376, 858, 475, 151)
        };
        private static readonly float[] RowTops = { 433, 490, 542, 592 };
        private static readonly string[] Labels = { "새 게임", "이어하기", "설정", "게임 종료" };
        private MagneticGameManager owner;
        private Texture2D background, logo, menu;
        private Material menuMaterial;
        private Font font;
        private GUIStyle bodyStyle;
        private IpolsDialogView dialogs;
        private float styleScale = -1f;
        private int selection, settingSelection;
        private bool settingsOpen;
        private Vector2 previousMouse;
        private float previousAxis;
        private float volume;
        private float originalEditorVolume;
        private IpolsGameplayMusic music;
        private int settingsClosedFrame = -1;

        public bool IsVisible => owner && (owner.TitleScreenActive || (settingsOpen && owner.IsPaused));
        public bool SettingsOpen => settingsOpen;
        public bool SettingsInputBlocked => settingsOpen || settingsClosedFrame == Time.frameCount;
        public int SelectedIndex => selection;
        public int SettingsSelectedIndex => settingSelection;
        public float MasterVolume => volume;
        public bool DialogAssetsReady => dialogs != null && dialogs.AssetsReady;
        // Checkpoints are currently session-only. Never advertise a nonexistent disk save.
        public bool CanContinue => false;
        public bool AssetsReady => background && logo && menu && menuMaterial;

        public void Initialize(MagneticGameManager manager)
        {
            owner = manager;
            music = owner.GetComponent<IpolsGameplayMusic>();
            dialogs = new IpolsDialogView();
            background = Resources.Load<Texture2D>("IpolsTitle/Background");
            logo = Resources.Load<Texture2D>("IpolsTitle/Logo");
            menu = Resources.Load<Texture2D>("IpolsTitle/Menu");
            var shader = Resources.Load<Shader>("Shaders/IpolsTitleMenu");
            if (shader && shader.isSupported)
                menuMaterial = new Material(shader) { hideFlags = HideFlags.DontSave };
            originalEditorVolume = AudioListener.volume;
            volume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumePreference, 1f));
            AudioListener.volume = volume;
            previousMouse = Input.mousePosition;
            if (!AssetsReady) Debug.LogError("이폴스 타이틀 이미지 또는 메뉴 셰이더를 불러오지 못했습니다.", this);
        }

        private void Update()
        {
            if (settingsOpen && owner && !owner.TitleScreenActive && !owner.IsPaused) CloseSettings();
            if (!IsVisible) return;
            int direction = 0;
            if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W)) direction = -1;
            if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) direction = 1;
            float axis = Input.GetAxisRaw("Vertical");
            if (Mathf.Abs(previousAxis) < .5f && Mathf.Abs(axis) >= .5f && direction == 0)
                direction = axis > 0f ? -1 : 1;
            previousAxis = axis;
            bool submit = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) ||
                          Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.JoystickButton0);
            bool back = Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.JoystickButton1);
            if (settingsOpen)
            {
                Vector2 settingsMouse = Input.mousePosition;
                if ((settingsMouse - previousMouse).sqrMagnitude > .5f)
                {
                    Vector2 point = new(settingsMouse.x, Screen.height - settingsMouse.y);
                    if (IpolsDialogView.ScreenRect(IpolsDialogView.VolumeRect).Contains(point)) settingSelection = 0;
                    else if (IpolsDialogView.ScreenRect(IpolsDialogView.MusicVolumeRect).Contains(point)) settingSelection = 1;
                    else if (!Application.isEditor && IpolsDialogView.ScreenRect(IpolsDialogView.ScreenModeRect).Contains(point)) settingSelection = 2;
                    else if (IpolsDialogView.ScreenRect(IpolsDialogView.BackRect).Contains(point)) settingSelection = 3;
                }
                previousMouse = settingsMouse;
                if (back) { CloseSettings(); return; }
                if (direction != 0) settingSelection = (settingSelection + direction + 4) % 4;
                if (settingSelection == 0)
                {
                    if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)) SetVolume(volume - .05f);
                    if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D)) SetVolume(volume + .05f);
                }
                if (settingSelection == 1 && music)
                {
                    if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)) music.SetVolume(music.Volume - .05f);
                    if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D)) music.SetVolume(music.Volume + .05f);
                }
                if (submit && settingSelection == 2) ToggleFullscreen();
                else if (submit && settingSelection == 3) CloseSettings();
                return;
            }
            if (direction != 0) MoveSelection(direction);
            Vector2 mouse = Input.mousePosition;
            if ((mouse - previousMouse).sqrMagnitude > .5f)
            {
                Vector2 point = new(mouse.x, Screen.height - mouse.y);
                for (int i = 0; i < 4; i++)
                    if (IsAvailable(i) && ScreenRect(MenuButtonRect(i)).Contains(point)) selection = i;
            }
            previousMouse = mouse;
            if (submit) ActivateSelected();
        }

        public void MoveSelection(int direction)
        {
            if (!IsVisible || settingsOpen || direction == 0) return;
            do { selection = (selection + (direction > 0 ? 1 : -1) + 4) % 4; }
            while (!IsAvailable(selection));
        }

        public void ActivateSelected()
        {
            if (!IsVisible || settingsOpen || !IsAvailable(selection)) return;
            switch (selection)
            {
                case 0: owner.BeginGame(); break;
                case 2: settingsOpen = true; settingSelection = 0; break;
                case 3:
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                    break;
            }
        }

        public void OpenGameplaySettings()
        {
            if (!owner || !owner.IsPaused || owner.TitleScreenActive) return;
            settingsOpen = true;
            settingSelection = 0;
            previousMouse = Input.mousePosition;
        }

        public void CloseSettings()
        {
            settingsOpen = false;
            selection = 2;
            settingsClosedFrame = Time.frameCount;
        }

        public void SetVolume(float value)
        {
            volume = Mathf.Clamp01(value);
            AudioListener.volume = volume;
            PlayerPrefs.SetFloat(VolumePreference, volume);
            PlayerPrefs.Save();
        }

        private static void ToggleFullscreen()
        {
            if (!Application.isEditor) Screen.fullScreen = !Screen.fullScreen;
        }

        private bool IsAvailable(int index) => index != 1 || CanContinue;
        private static Rect MenuButtonRect(int index) => new(527, RowTops[index] - 3, 231, 53);

        private void OnGUI()
        {
            if (!IsVisible) return;
            var previousMatrix = GUI.matrix;
            var previousColor = GUI.color;
            int previousDepth = GUI.depth;
            GUI.matrix = Matrix4x4.identity;
            GUI.color = Color.white;
            GUI.depth = -1000;
            try
            {
                if (owner.TitleScreenActive)
                {
                    GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.blackTexture);
                    if (background) GUI.DrawTexture(ScreenRect(new Rect(0, 0, 1280, 720)), background);
                    if (logo && !settingsOpen) GUI.DrawTexture(ScreenRect(new Rect(294, 72, 692, 230.667f)), logo);
                }
                EnsureStyles();
                if (settingsOpen) DrawSettings();
                else DrawMenu();
            }
            finally
            {
                GUI.matrix = previousMatrix;
                GUI.color = previousColor;
                GUI.depth = previousDepth;
            }
        }

        private void DrawMenu()
        {
            const float artScale = .31f;
            for (int i = 0; i < Labels.Length; i++)
            {
                bool active = selection == i && IsAvailable(i);
                var source = LabelSources[i];
                var target = new Rect(640 - source.width * artScale * .5f, RowTops[i],
                    source.width * artScale, source.height * artScale);
                if (menuMaterial && menu)
                    DrawMenuArt(target, source, IsAvailable(i) ? active ? 1 : 0 : 2);
                else
                    GUI.Label(ScreenRect(MenuButtonRect(i)), Labels[i], bodyStyle);
                if (active)
                {
                    // Reuse the approved cursor and underline, independently of the selected label.
                    var cursor = new Rect(302, 348, 139, 131);
                    DrawMenuArt(new Rect(target.x - 43, RowTops[i] + 3, 43.09f, 40.61f), cursor, 1);
                    var line = new Rect(446, 487, 384, 50);
                    DrawMenuArt(new Rect(640 - target.width * .5f, RowTops[i] + 46,
                        target.width, 11), line, 1);
                }
                if (IsAvailable(i) && GUI.Button(ScreenRect(MenuButtonRect(i)), GUIContent.none, GUIStyle.none))
                {
                    selection = i;
                    ActivateSelected();
                    return;
                }
            }
            if (ScreenRect(MenuButtonRect(1)).Contains(Event.current.mousePosition))
                GUI.Label(ScreenRect(new Rect(480, 666, 320, 25)), "저장된 진행이 없습니다", bodyStyle);
        }

        private void DrawMenuArt(Rect target, Rect source, int state)
        {
            if (Event.current.type != EventType.Repaint || !menu || !menuMaterial) return;
            var uv = new Rect(source.x / menu.width, 1f - source.yMax / menu.height,
                source.width / menu.width, source.height / menu.height);
            menuMaterial.SetFloat("_State", state);
            menuMaterial.SetColor("_Accent", Accent);
            menuMaterial.SetVector("_UvBounds", new Vector4(uv.xMin, uv.yMin, uv.xMax, uv.yMax));
            Graphics.DrawTexture(ScreenRect(target), menu, uv, 0, 0, 0, 0, Color.white, menuMaterial);
        }

        private void DrawSettings()
        {
            var previousMatrix = GUI.matrix;
            var viewport = PrototypeCamera2D.GetPresentationRect();
            GUI.matrix = Matrix4x4.TRS(new Vector3(viewport.x, viewport.y, 0), Quaternion.identity,
                new Vector3(viewport.width / 1280f, viewport.height / 720f, 1));
            dialogs.Begin(IpolsDialogView.Window.Settings);
            try
            {
                dialogs.Text(new Rect(245, 308, 400, 74), "전체 음량", 43, alignment: TextAnchor.MiddleLeft);
                dialogs.Text(new Rect(996, 308, 298, 74), Mathf.RoundToInt(volume * 100) + "%", 43,
                    alignment: TextAnchor.MiddleRight);
                float value = dialogs.Slider(volume, settingSelection == 0);
                if (!Mathf.Approximately(value, volume)) { settingSelection = 0; SetVolume(value); }
                float musicVolume = music ? music.Volume : 0f;
                dialogs.Text(new Rect(245, 467, 600, 48), "배경음악 음량", 38, alignment: TextAnchor.MiddleLeft);
                dialogs.Text(new Rect(996, 467, 298, 48), Mathf.RoundToInt(musicVolume * 100) + "%", 38,
                    alignment: TextAnchor.MiddleRight);
                float newMusicVolume = dialogs.Slider(musicVolume, settingSelection == 1,
                    IpolsDialogView.MusicVolumeRect, "Ipols.DialogMusicVolume");
                if (music && !Mathf.Approximately(newMusicVolume, musicVolume))
                {
                    settingSelection = 1;
                    music.SetVolume(newMusicVolume);
                }
                if (dialogs.Button(IpolsDialogView.ScreenModeRect,
                    Screen.fullScreen ? "화면 모드  ·  전체 화면" : "화면 모드  ·  창 모드",
                    settingSelection == 2, enabled: !Application.isEditor)) ToggleFullscreen();
                if (dialogs.Button(IpolsDialogView.BackRect, "돌아가기", settingSelection == 3, "Esc")) CloseSettings();
                dialogs.Text(new Rect(244, 831, 1048, 36), "← → 음량 조절     Esc 돌아가기", 25,
                    new Color(.55f, .64f, .75f));
            }
            finally { dialogs.End(); GUI.matrix = previousMatrix; }
        }

        private void EnsureStyles()
        {
            float scale = PrototypeCamera2D.GetPresentationRect().width / 1280f;
            if (bodyStyle != null && Mathf.Approximately(scale, styleScale)) return;
            if (!font) font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Noto Sans CJK KR", "Arial" }, 20);
            styleScale = scale;
            bodyStyle = new GUIStyle(GUI.skin.label) { font = font, fontSize = Mathf.RoundToInt(15 * scale),
                alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(.84f, .89f, .94f) } };
        }

        private static Rect ScreenRect(Rect rect)
        {
            var viewport = PrototypeCamera2D.GetPresentationRect();
            float scale = viewport.width / 1280f;
            return new Rect(viewport.x + rect.x * scale, viewport.y + rect.y * scale,
                rect.width * scale, rect.height * scale);
        }

        private void OnDestroy()
        {
            dialogs?.Dispose();
            if (Application.isEditor) AudioListener.volume = originalEditorVolume;
            if (menuMaterial) Destroy(menuMaterial);
            if (font) Destroy(font);
        }
    }
}
