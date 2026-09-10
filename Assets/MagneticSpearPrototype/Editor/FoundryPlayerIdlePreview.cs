using System;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototype.Editor
{
    // Persistent SpriteRenderer authoring preview, using only an existing white
    // sprite. The actual player is still created by FoundryStageController.
    // Stage.Awake hides the existing preview root, including this new child.
    public static class FoundryPlayerIdlePreview
    {
        private const string RootName = "IDLE PREVIEW - Articulated Magnetic Spear";
        private const string TilePath = "Assets/MagneticSpearPrototype/Data/IronFoundry/Decoration_White.asset";

        [CliCommand("foundry_player_idle_preview_status", "Read the edit-mode articulated idle preview, without modifying or saving the scene.")]
        public static object Status()
        {
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            var preview = stage ? stage.editorPlayerPreview : null;
            var root = preview ? preview.transform.Find(RootName) : null;
            return new { preview = preview ? preview.name : null,
                hasArticulatedIdle = root != null,
                visible = root != null && root.gameObject.activeInHierarchy,
                spriteParts = root ? root.GetComponentsInChildren<SpriteRenderer>(true).Length : 0,
                sceneDirty = stage && stage.gameObject.scene.isDirty };
        }

        [CliCommand("foundry_player_idle_preview_apply", "Edit mode only: add an articulated idle preview using the existing white sprite; preserve original preview objects inactive. Undo supported; does NOT save the scene.")]
        public static object Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이 종료 후 편집 모드에서만 적용하세요.");
            var stage = Object.FindFirstObjectByType<FoundryStageController>();
            if (!stage || !stage.editorPlayerPreview || !stage.playerStart)
                throw new InvalidOperationException("기존 Foundry 스테이지/시작점/편집 미리보기가 필요합니다.");
            var preview = stage.editorPlayerPreview;
            if (preview.transform.Find(RootName)) return Status();
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(TilePath);
            var sprite = tile ? tile.sprite : null;
            if (!sprite || sprite.bounds.size.x <= 0f || sprite.bounds.size.y <= 0f)
                throw new InvalidOperationException("기존 Decoration_White.sprite를 찾을 수 없습니다.");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("자기창 편집 미리보기 자세 맞추기");
            try
            {
                // Never replace/reposition the referenced root, start marker or
                // existing user-authored children. Only the known old proxy is hidden.
                foreach (var name in new[] { "Coat", "Head", "Scarf" })
                {
                    var old = preview.transform.Find(name);
                    if (!old) continue;
                    Undo.RecordObject(old.gameObject, "기존 미리보기 보존");
                    old.gameObject.SetActive(false);
                }
                var created = new GameObject(RootName);
                Undo.RegisterCreatedObjectUndo(created, "분절된 편집 미리보기 추가");
                created.transform.SetParent(preview.transform, false);
                var root = created.transform;
                var dark = new Color(0.065f, 0.09f, 0.14f);
                var rear = new Color(0.10f, 0.14f, 0.20f);
                var jacket = new Color(0.85f, 0.87f, 0.91f);
                var sleeve = new Color(0.48f, 0.56f, 0.64f);
                var cyan = new Color(0.24f, 0.77f, 1f);
                Rect(root, sprite, "Hip Belt", new Vector2(0f, .8f), new Vector2(.46f, .22f), dark, 20);
                Rect(root, sprite, "Light Gray Short Jacket", new Vector2(0f, 1.08f), new Vector2(.76f, .76f), jacket, 22);
                Rounded(root, sprite, "Head", new Vector2(0f, 1.68f), new Vector2(.52f, .52f), new Color(.84f, .66f, .53f), 23);
                Rounded(root, sprite, "High Black Ponytail", new Vector2(-.27f, 1.86f), new Vector2(.63f, .38f), new Color(.02f, .035f, .06f), 24);
                Rounded(root, sprite, "Blue Core Belt", new Vector2(0f, .88f), new Vector2(.28f, .28f), cyan, 25);
                Limb(root, sprite, "Rear Thigh", new Vector2(-.13f, .81f), new Vector2(-.16f, .43f), .21f, rear, 19);
                Limb(root, sprite, "Rear Shin", new Vector2(-.16f, .43f), new Vector2(-.22f, .09f), .18f, rear, 19);
                Limb(root, sprite, "Front Thigh", new Vector2(.13f, .81f), new Vector2(.18f, .43f), .23f, dark, 21);
                Limb(root, sprite, "Front Shin", new Vector2(.18f, .43f), new Vector2(.22f, .09f), .19f, dark, 21);
                Limb(root, sprite, "Rear Upper Sleeve", new Vector2(-.27f, 1.29f), new Vector2(-.39f, 1.15f), .20f, sleeve, 21);
                Limb(root, sprite, "Rear Forearm", new Vector2(-.39f, 1.15f), new Vector2(-.30f, .98f), .17f, sleeve, 21);
                Limb(root, sprite, "Front Upper Sleeve", new Vector2(.25f, 1.29f), new Vector2(.40f, 1.12f), .21f, jacket, 24);
                Limb(root, sprite, "Front Forearm", new Vector2(.40f, 1.12f), new Vector2(.48f, 1.08f), .17f, jacket, 24);
                Rect(root, sprite, "Rear Boot", new Vector2(-.17f, .09f), new Vector2(.29f, .15f), rear, 20);
                Rect(root, sprite, "Front Boot", new Vector2(.27f, .09f), new Vector2(.31f, .16f), dark, 22);
                Rounded(root, sprite, "Wrist Device", new Vector2(.48f, 1.08f), new Vector2(.14f, .14f), cyan, 25);

                // Same idle rightward grip and reduced spear dimensions as runtime.
                var grip = new Vector2(.48f, 1.08f);
                Rect(root, sprite, "Spear Shaft", grip + Vector2.right * (.2f * .63f),
                    new Vector2(3.35f * .63f, .14f * .74f), new Color(.288f, .33f, .388f), 30);
                Rect(root, sprite, "Rear Cap", grip + Vector2.left * (1.58f * .63f),
                    new Vector2(.32f * .63f, .32f * .74f), new Color(.25f, .31f, .38f), 31);
                Rounded(root, sprite, "Held State Ring", grip + Vector2.left * (1.18f * .63f),
                    new Vector2(.34f * .63f, .34f * .74f), new Color(.72f, .77f, .82f), 32);
                // Pixel-stepped vector silhouette, not a new generated image asset.
                const int tipSlices = 8;
                for (int i = 0; i < tipSlices; i++)
                {
                    float x = (i + .5f) / tipSlices;
                    Rect(root, sprite, "Spear Tip " + i,
                        grip + Vector2.right * ((2.05f - .36f + .72f * x) * .63f),
                        new Vector2(.72f * .63f / tipSlices, .62f * .74f * (1f - x)),
                        new Color(.85f, .89f, .93f), 31);
                }
                EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
                Undo.CollapseUndoOperations(group);
                SceneView.RepaintAll();
                return Status();
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        private static Transform Rect(Transform parent, Sprite sprite, string name, Vector2 position,
            Vector2 size, Color color, int order)
        {
            var part = new GameObject(name);
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localScale = new Vector3(size.x / sprite.bounds.size.x, size.y / sprite.bounds.size.y, 1f);
            var renderer = part.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite; renderer.color = color; renderer.sortingOrder = order;
            return part.transform;
        }

        private static void Limb(Transform parent, Sprite sprite, string name, Vector2 from, Vector2 to,
            float width, Color color, int order)
        {
            var offset = to - from;
            var part = Rect(parent, sprite, name, (from + to) * .5f,
                new Vector2(width, offset.magnitude + width * .15f), color, order);
            part.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg - 90f);
        }

        private static void Rounded(Transform parent, Sprite sprite, string name, Vector2 center,
            Vector2 size, Color color, int order)
        {
            // Five flat strips approximate the runtime round mesh silhouette
            // with persistent ordinary SpriteRenderer geometry.
            for (int i = 0; i < 5; i++)
            {
                float y = (i - 2) / 2.5f;
                float width = Mathf.Sqrt(1f - y * y);
                Rect(parent, sprite, name + " " + i, center + Vector2.up * (y * size.y * .5f),
                    new Vector2(size.x * width, size.y / 5f), color, order);
            }
        }
    }
}
