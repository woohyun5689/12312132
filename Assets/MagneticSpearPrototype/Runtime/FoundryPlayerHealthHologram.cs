using UnityEngine;
using UnityEngine.Rendering;

namespace MagneticSpearPrototype
{
    // Reads health only. The shader draws the cells, bracket, glow and lost-health
    // residue on one transparent quad inside the existing pixel camera render.
    [DisallowMultipleComponent]
    public sealed class FoundryPlayerHealthHologram : MonoBehaviour
    {
        [Header("캐릭터 옆 체력 표시")]
        [Min(.1f)] public float expandedDuration = 2f;
        public Vector2 compactSize = new Vector2(.26f, .52f);
        public Vector2 expandedSize = new Vector2(.52f, 1.28f);
        [Tooltip("플레이어 중심에서 표시 오른쪽 끝까지의 왼쪽 거리")]
        public float leftOffset = .56f;
        public float heightOffset = 1.2f;

        private static readonly int HealthId = Shader.PropertyToID("_Health");
        private static readonly int MaximumId = Shader.PropertyToID("_MaxHealth");
        private static readonly int PreviousId = Shader.PropertyToID("_PreviousHealth");
        private static readonly int DamageId = Shader.PropertyToID("_DamageAge");
        private static readonly int ExpansionId = Shader.PropertyToID("_Expansion");
        private static readonly int ClockId = Shader.PropertyToID("_Clock");
        private static readonly int GridId = Shader.PropertyToID("_PixelGrid");
        private MagneticSpearPlayer player;
        private FoundryStageController stage;
        private Camera stageCamera;
        private MeshRenderer hologramRenderer;
        private Mesh mesh;
        private Material material;
        private MaterialPropertyBlock properties;
        private int previousHealth;
        private int previousMaximum;
        private int lostFromHealth;
        private float damageAge = 10f;
        private float expansion;
        private float clock;

        public static void Attach(MagneticSpearPlayer player, FoundryStageController stage, Camera camera)
        {
            var host = new GameObject("Character Health Hologram");
            // Outside the animated/mirrored visual root: turning, wall climbing
            // and spear poses must not flip or rotate the health indicator.
            host.layer = player.gameObject.layer;
            host.transform.SetParent(player.transform, false);
            host.AddComponent<FoundryPlayerHealthHologram>().Initialize(player, stage, camera);
        }

        private void Initialize(MagneticSpearPlayer target, FoundryStageController owner, Camera camera)
        {
            player = target;
            stage = owner;
            stageCamera = camera;
            var shader = Resources.Load<Shader>("Shaders/PlayerHealthHologram");
            if (!shader || !shader.isSupported)
            {
                Debug.LogWarning("캐릭터 체력 홀로그램 셰이더를 사용할 수 없습니다.", this);
                enabled = false;
                return;
            }

            material = new Material(shader)
            {
                name = "Character Health Hologram (Runtime)",
                hideFlags = HideFlags.DontSave
            };
            mesh = new Mesh { name = "Character Health Quad", hideFlags = HideFlags.DontSave };
            mesh.vertices = new[]
            {
                new Vector3(-.5f, -.5f, 0f), new Vector3(.5f, -.5f, 0f),
                new Vector3(.5f, .5f, 0f), new Vector3(-.5f, .5f, 0f)
            };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            hologramRenderer = gameObject.AddComponent<MeshRenderer>();
            hologramRenderer.sharedMaterial = material;
            hologramRenderer.sortingOrder = 32000;
            hologramRenderer.shadowCastingMode = ShadowCastingMode.Off;
            hologramRenderer.receiveShadows = false;
            hologramRenderer.lightProbeUsage = LightProbeUsage.Off;
            hologramRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            properties = new MaterialPropertyBlock();
            previousMaximum = Mathf.Max(1, player.MaxHealth);
            previousHealth = lostFromHealth = Mathf.Clamp(player.Health, 0, previousMaximum);
            UpdatePresentation();
        }

        private void LateUpdate()
        {
            if (!hologramRenderer) return;
            if (!player || !stage || !player.isActiveAndEnabled)
            {
                hologramRenderer.enabled = false;
                return;
            }

            int maximum = Mathf.Max(1, player.MaxHealth);
            int health = Mathf.Clamp(player.Health, 0, maximum);
            // Recovery and maximum-health changes discard the previous life's
            // damage animation rather than leaving an amber cell after respawn.
            if (maximum != previousMaximum || health > previousHealth)
            {
                lostFromHealth = health;
                damageAge = 10f;
                expansion = 0f;
            }
            else if (health < previousHealth)
            {
                lostFromHealth = damageAge < .85f ? Mathf.Max(lostFromHealth, previousHealth) : previousHealth;
                damageAge = 0f;
            }
            previousHealth = health;
            previousMaximum = maximum;
            hologramRenderer.enabled = !stage.IsPaused && !stage.IsCleared && !player.ExteriorArrivalActive;
            if (!hologramRenderer.enabled) return;

            // Animate through brief combat hit-stop, but freeze in the pause menu.
            float delta = Time.unscaledDeltaTime;
            clock += delta;
            damageAge += delta;
            float targetExpansion = damageAge < expandedDuration ? 1f : 0f;
            expansion = Mathf.MoveTowards(expansion, targetExpansion,
                delta / (targetExpansion > expansion ? .12f : .28f));
            UpdatePresentation();
        }

        private void UpdatePresentation()
        {
            float eased = Mathf.SmoothStep(0f, 1f, expansion);
            Vector2 size = Vector2.Lerp(compactSize, expandedSize, eased);
            size.x = Mathf.Max(.1f, size.x);
            size.y = Mathf.Max(.2f, size.y);
            transform.localScale = new Vector3(size.x, size.y, 1f);
            // Anchor the right edge so expansion grows away from the body.
            transform.localPosition = new Vector3(-leftOffset - size.x * .5f, heightOffset, 0f);
            transform.localRotation = Quaternion.identity;

            float pixelsPerUnit = 24f;
            if (stageCamera)
            {
                int pixelHeight = stageCamera.targetTexture ? stageCamera.targetTexture.height : stageCamera.pixelHeight;
                pixelsPerUnit = pixelHeight / Mathf.Max(.01f, stageCamera.orthographicSize * 2f);
            }
            Vector3 worldSize = transform.lossyScale;
            properties.SetVector(GridId, new Vector4(
                Mathf.Max(4f, Mathf.Round(Mathf.Abs(worldSize.x) * pixelsPerUnit)),
                Mathf.Max(8f, Mathf.Round(Mathf.Abs(worldSize.y) * pixelsPerUnit)), 0f, 0f));
            properties.SetFloat(HealthId, previousHealth);
            properties.SetFloat(MaximumId, previousMaximum);
            properties.SetFloat(PreviousId, lostFromHealth);
            properties.SetFloat(DamageId, damageAge);
            properties.SetFloat(ExpansionId, eased);
            properties.SetFloat(ClockId, clock);
            hologramRenderer.SetPropertyBlock(properties);
        }

        private void OnDisable()
        {
            if (hologramRenderer) hologramRenderer.enabled = false;
        }

        private void OnDestroy()
        {
            if (material) Destroy(material);
            if (mesh) Destroy(mesh);
        }
    }
}
