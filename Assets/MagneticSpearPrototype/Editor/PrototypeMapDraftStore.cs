using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using MagneticSpearPrototype;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MagneticSpearPrototypeEditor
{
    [Serializable]
    internal sealed class PrototypeMapDraftItem
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string FeatureId;
        public string Name;
        public Vector2 Position;
        public Vector2 Size = Vector2.one;
        public float Rotation;
        public Vector2 Destination;
        public Vector2 SwitchPosition;
        public Vector2 SwitchSize = Vector2.one;
        public float SwitchRotation;
        public string SwitchName = "창 스위치 · 연결된 문을 열기";
        public bool SwitchEnabled = true;
        public float MoveSpeed = 2.2f;
        public string Text = "";
        public EnemyArchetype EnemyType = EnemyArchetype.IronShardSwarm;
        public bool Enabled = true;
        public string SourceGlobalId = "";
        public string SourceStableId = "";
        public string SourceFingerprint = "";
        public int SourceInstanceId;
        public bool IsExisting => SourceInstanceId != 0 || !string.IsNullOrEmpty(SourceGlobalId);
    }

    // This file lives in Library, outside Assets and scene/Excel synchronization.
    [FilePath("Library/MagneticSpear/MapDraft.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class PrototypeMapDraftStore : ScriptableSingleton<PrototypeMapDraftStore>
    {
        [SerializeField] private PrototypeMapDraftSession session = new();
        public List<PrototypeMapDraftItem> Items => session.Items;
        public string ScenePath => session.ScenePath;
        public string StageId => session.StageId;
        public bool PersistChanges { get; set; } = true;
        public void SaveDraft() { if (PersistChanges) Save(true); }

        public PrototypeMapDraftItem Add(PrototypeWorldAuthoring world, string featureId, Vector2 position)
        {
            Undo.RecordObject(this, "도우미 초안에 기능 추가");
            var item = session.Add(world, featureId, position);
            SaveDraft();
            return item;
        }

        public PrototypeMapDraftItem Capture(PrototypeWorldAuthoring world, Component source)
        {
            Undo.RecordObject(this, "씬 기능을 도우미 초안으로 가져오기");
            var item = session.Capture(world, source);
            SaveDraft();
            return item;
        }

        public void Remove(PrototypeMapDraftItem item)
        {
            Undo.RecordObject(this, "도우미 초안에서 제외");
            session.Remove(item);
            SaveDraft();
        }

        public PrototypeMapDraftItem Duplicate(PrototypeMapDraftItem item)
        {
            Undo.RecordObject(this, "도우미 초안 복제");
            var result = session.Duplicate(item);
            SaveDraft();
            return result;
        }

        public void Clear()
        {
            Undo.RecordObject(this, "도우미 초안 비우기");
            session.Clear();
            SaveDraft();
        }

        public List<string> Validate(PrototypeWorldAuthoring world) => session.Validate(world);
        public int Apply(PrototypeWorldAuthoring world)
        {
            int count = session.Apply(world);
            SaveDraft();
            return count;
        }

        public static string FeatureIdFor(Component source) => PrototypeMapDraftSession.FeatureIdFor(source);
        public static bool IsSingleton(string featureId) => PrototypeMapDraftSession.IsSingleton(featureId);
    }

    // Plain managed data permits isolated tests without ever loading or overwriting the user's draft.
    [Serializable]
    internal sealed class PrototypeMapDraftSession
    {
        public List<PrototypeMapDraftItem> Items = new();
        public string ScenePath = "";
        public string StageId = "";
        [SerializeField] private string worldGlobalId = "";
        [SerializeField] private int worldInstanceId;
        [SerializeField] private int sceneHandle;

        public static bool IsSingleton(string id) => id is "player" or "camera" or "boss" or "core";
        public static string FeatureIdFor(Component source)
        {
            if (source is PrototypeSpawnAuthoring spawn)
                return spawn.Kind switch
                {
                    PrototypeSpawnKind.Player => "player", PrototypeSpawnKind.CameraStart => "camera",
                    PrototypeSpawnKind.Checkpoint => "checkpoint", PrototypeSpawnKind.Tutorial => "tutorial",
                    PrototypeSpawnKind.Boss => "boss", PrototypeSpawnKind.RecordCore => "core",
                    PrototypeSpawnKind.Enemy => spawn.EnemyType switch
                    {
                        EnemyArchetype.MagnetizedGuard => "guard", EnemyArchetype.ArmoredCrusher => "crusher", _ => "swarm"
                    },
                    _ => null
                };
            if (source is PrototypeLevelPieceAuthoring piece)
                return piece.Kind switch
                {
                    PrototypeLevelPieceKind.MovingPlatform => "platform",
                    PrototypeLevelPieceKind.LockedDoor or PrototypeLevelPieceKind.DoorSwitch => "door", _ => null
                };
            return null;
        }

        public PrototypeMapDraftItem Add(PrototypeWorldAuthoring world, string featureId, Vector2 position)
        {
            CheckBinding(world);
            if (featureId != "player" && featureId != "camera" && !PrototypeMapFeatureFactory.Features.Any(f => f.Id == featureId))
                throw new InvalidOperationException("지원하지 않는 기능입니다: " + featureId);
            if (!Finite(position)) throw new InvalidOperationException("배치 좌표에는 유한한 숫자를 입력하세요.");
            if (IsSingleton(featureId))
            {
                var pending = Items.FirstOrDefault(i => i.FeatureId == featureId);
                if (pending != null) return pending;
                var existing = world.GetComponentsInChildren<PrototypeSpawnAuthoring>(true).Where(s => FeatureIdFor(s) == featureId).ToArray();
                if (existing.Length > 1) throw new InvalidOperationException("같은 종류의 필수 지점이 여러 개입니다. 씬의 중복을 먼저 확인하세요.");
                if (existing.Length == 1) return Capture(world, existing[0]);
                if (featureId is "player" or "camera")
                    throw new InvalidOperationException("현재 씬에 기존 시작점이 없습니다. 플레이어/카메라 저작 지점을 먼저 복구하세요.");
            }

            var feature = PrototypeMapFeatureFactory.Features.First(f => f.Id == featureId);
            var item = new PrototypeMapDraftItem
            {
                FeatureId = featureId, Name = feature.Label, Position = position,
                Destination = position + Vector2.right * 5f, SwitchPosition = position + Vector2.left * 3f,
                Size = featureId switch
                {
                    "platform" => new Vector2(3.2f, 0.42f), "door" => new Vector2(1f, 4f),
                    "checkpoint" => new Vector2(1.35f, 3.2f), "tutorial" => new Vector2(3f, 3f),
                    "boss" => new Vector2(2.25f, 3.7f), _ => Vector2.one
                },
                Text = featureId == "checkpoint" ? "새 체크포인트" : featureId == "tutorial" ? "여기에 안내 문구를 입력하세요." : "",
                EnemyType = featureId switch
                {
                    "guard" => EnemyArchetype.MagnetizedGuard, "crusher" => EnemyArchetype.ArmoredCrusher, _ => EnemyArchetype.IronShardSwarm
                }
            };
            Bind(world);
            Items.Add(item);
            return item;
        }

        public PrototypeMapDraftItem Capture(PrototypeWorldAuthoring world, Component source)
        {
            CheckBinding(world);
            source = CanonicalSource(world, source);
            var existing = Items.FirstOrDefault(i => i.IsExisting && Resolve(world, i) == source);
            if (existing != null) return existing;
            var item = Snapshot(world, source);
            item.SourceGlobalId = PersistentId(source);
            item.SourceInstanceId = source.GetInstanceID();
            item.SourceStableId = StableId(source);
            item.SourceFingerprint = Fingerprint(world, source);
            Bind(world);
            Items.Add(item);
            return item;
        }

        public void Remove(PrototypeMapDraftItem item)
        {
            if (item != null) Items.RemoveAll(i => i.Id == item.Id);
            if (Items.Count == 0) Clear();
        }

        public PrototypeMapDraftItem Duplicate(PrototypeMapDraftItem item)
        {
            if (item == null || !Items.Contains(item)) throw new InvalidOperationException("복제할 초안을 선택하세요.");
            if (IsSingleton(item.FeatureId)) throw new InvalidOperationException("플레이어·카메라·보스·코어는 스테이지에 하나만 사용하므로 복제할 수 없습니다.");
            var copy = JsonUtility.FromJson<PrototypeMapDraftItem>(JsonUtility.ToJson(item));
            copy.Id = Guid.NewGuid().ToString("N");
            copy.SourceGlobalId = copy.SourceStableId = copy.SourceFingerprint = "";
            copy.SourceInstanceId = 0;
            copy.Name += " (복사)";
            copy.Position += Vector2.one;
            copy.Destination += Vector2.one;
            copy.SwitchPosition += Vector2.one;
            Items.Add(copy);
            return copy;
        }

        public void Clear()
        {
            Items.Clear();
            ScenePath = StageId = worldGlobalId = "";
            worldInstanceId = sceneHandle = 0;
        }

        public List<string> Validate(PrototypeWorldAuthoring world)
        {
            var errors = new List<string>();
            try { CheckBinding(world); }
            catch (Exception ex) { errors.Add(ex.Message); return errors; }
            if (EditorApplication.isPlayingOrWillChangePlaymode) errors.Add("플레이를 정지한 뒤 씬에 적용하세요.");
            if (Items.Count == 0) return errors;
            if (!world.gameObject.activeInHierarchy) errors.Add("스테이지 저작 루트나 그 부모가 꺼져 있습니다. 씬에서 활성화한 뒤 적용하세요.");
            if (world.GetComponentsInChildren<PrototypeWorldAuthoring>(true).Length != 1)
                errors.Add("중첩된 스테이지 루트가 있습니다. 적용할 스테이지를 분리하세요.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var touched = new HashSet<int>();
            foreach (var item in Items)
            {
                if (item == null) { errors.Add("손상된 초안 항목이 있습니다."); continue; }
                var label = string.IsNullOrWhiteSpace(item.Name) ? "이름 없는 기능" : item.Name;
                if (string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id)) errors.Add(label + ": 초안 ID가 없거나 중복됩니다.");
                if (string.IsNullOrWhiteSpace(item.Name)) errors.Add(label + ": 이름을 입력하세요.");
                if (!Finite(item.Position) || !Positive(item.Size) || !Finite(item.Rotation)) errors.Add(label + ": 위치·크기·회전을 확인하세요. 크기는 0보다 커야 합니다.");
                if (!Enum.IsDefined(typeof(EnemyArchetype), item.EnemyType)) errors.Add(label + ": 지원하지 않는 적 종류입니다.");
                if (item.FeatureId == "platform" && (!Finite(item.Destination) || !Finite(item.MoveSpeed) || item.MoveSpeed <= 0f || Vector2.Distance(item.Position, item.Destination) < 0.01f))
                    errors.Add(label + ": 발판 속도는 양수이고 도착점은 출발점과 달라야 합니다.");
                if (item.FeatureId == "door" && (!Finite(item.SwitchPosition) || !Positive(item.SwitchSize) || !Finite(item.SwitchRotation)))
                    errors.Add(label + ": 스위치 위치·크기·회전을 확인하세요.");
                if (item.FeatureId == "door" && !item.Enabled && item.SwitchEnabled)
                    errors.Add(label + ": 문이 꺼져 있으면 연결된 스위치도 꺼 주세요.");
                if (item.FeatureId != "player" && item.FeatureId != "camera" && !PrototypeMapFeatureFactory.Features.Any(f => f.Id == item.FeatureId))
                    errors.Add(label + ": 지원하지 않는 기능 종류입니다.");
                if (!item.IsExisting && item.FeatureId is "player" or "camera") errors.Add(label + ": 기존 플레이어/카메라 시작점을 가져와 수정하세요.");
                if (item.IsExisting)
                {
                    try
                    {
                        var source = Resolve(world, item);
                        if (source == null) throw new InvalidOperationException("원본이 삭제되었거나 다른 스테이지로 이동했습니다. 초안에서 제외한 뒤 다시 가져오세요.");
                        if (item.Enabled && source.transform.parent != null && !source.transform.parent.gameObject.activeInHierarchy)
                            throw new InvalidOperationException("원본의 부모 그룹이 꺼져 있습니다. 씬에서 부모를 활성화한 뒤 적용하세요.");
                        if (FeatureIdFor(source) != item.FeatureId) throw new InvalidOperationException("원본의 기능 종류가 바뀌었습니다. 초안에서 제외한 뒤 다시 가져오세요.");
                        if (!string.IsNullOrEmpty(item.SourceStableId) && !string.Equals(StableId(source), item.SourceStableId, StringComparison.Ordinal))
                            throw new InvalidOperationException("원본 데이터 ID가 바뀌었습니다. 초안에서 제외한 뒤 다시 가져오세요.");
                        if (!string.Equals(Fingerprint(world, source), item.SourceFingerprint, StringComparison.Ordinal))
                            throw new InvalidOperationException("가져온 후 씬 원본이 수정되었습니다. 변경을 덮어쓰지 않았습니다. 초안에서 제외한 뒤 다시 가져오세요.");
                        if (source is PrototypeLevelPieceAuthoring { Kind: PrototypeLevelPieceKind.LockedDoor } door && item.SwitchEnabled)
                        {
                            var control = DoorSwitch(world, door);
                            if (control.transform.parent != null && !control.transform.parent.gameObject.activeInHierarchy)
                                throw new InvalidOperationException("스위치의 부모 그룹이 꺼져 있습니다. 씬에서 부모를 활성화한 뒤 적용하세요.");
                        }
                        foreach (var changedObject in AffectedObjects(world, source))
                            if (!touched.Add(changedObject.GetInstanceID()))
                                throw new InvalidOperationException("다른 초안과 같은 원본·도착점·스위치를 수정합니다. 중복 초안을 제외하세요.");
                    }
                    catch (Exception ex) { errors.Add(label + ": " + ex.Message); }
                }
                if (IsSingleton(item.FeatureId))
                {
                    if (!item.Enabled) errors.Add(label + ": 필수 지점은 활성 상태로 유지해야 합니다.");
                    var sources = world.GetComponentsInChildren<PrototypeSpawnAuthoring>(true).Where(s => FeatureIdFor(s) == item.FeatureId).ToArray();
                    if (Items.Count(i => i != null && i.FeatureId == item.FeatureId) > 1 || sources.Length > (item.IsExisting ? 1 : 0))
                        errors.Add(label + ": 같은 종류의 필수 지점이 중복됩니다. 기존 지점을 가져와 수정하세요.");
                }
            }
            return errors.Distinct().ToList();
        }

        public int Apply(PrototypeWorldAuthoring world) => ApplyInternal(world, null);

        private int ApplyInternal(PrototypeWorldAuthoring world, Action<int> afterItemForTest)
        {
            var errors = Validate(world);
            if (errors.Count > 0) throw new InvalidOperationException(string.Join("\n", errors));
            if (Items.Count == 0) return 0;
            const string undoName = "맵 제작 도우미 초안을 씬에 적용";
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(undoName);
            int count = Items.Count;
            try
            {
                Undo.RegisterCompleteObjectUndo(world, undoName);
                int applied = 0;
                foreach (var item in Items)
                {
                    Component primary;
                    if (item.IsExisting)
                    {
                        primary = Resolve(world, item);
                        Undo.RegisterCompleteObjectUndo(AffectedObjects(world, primary).Distinct().ToArray(), undoName);
                    }
                    else
                    {
                        var created = PrototypeMapFeatureFactory.Create(world, item.FeatureId, item.Position, false);
                        Undo.RegisterCreatedObjectUndo(created, undoName);
                        primary = item.FeatureId is "platform" or "door"
                            ? created.GetComponentsInChildren<PrototypeLevelPieceAuthoring>(true).First(p => p.Kind != PrototypeLevelPieceKind.DoorSwitch)
                            : created.GetComponent<PrototypeSpawnAuthoring>();
                    }
                    ApplyItem(world, item, primary);
                    afterItemForTest?.Invoke(++applied);
                }
                world.RefreshChildren();
                EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
                // Draft clearing is intentionally not in scene Undo: Undo restores the map,
                // and the user can explicitly capture objects for a subsequent draft.
                Clear();
                return count;
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                throw;
            }
            finally { Undo.IncrementCurrentGroup(); }
        }

        private static void ApplyItem(PrototypeWorldAuthoring world, PrototypeMapDraftItem item, Component primary)
        {
            primary.gameObject.name = item.Name.Trim();
            if (primary is PrototypeSpawnAuthoring spawn)
            {
                spawn.Configure(spawn.Kind, item.Position, item.Size, item.EnemyType, item.Text, spawn.SpawnId);
                spawn.transform.rotation = Quaternion.Euler(0f, 0f, item.Rotation);
            }
            else if (primary is PrototypeLevelPieceAuthoring piece)
            {
                piece.Configure(piece.Kind, item.Position, item.Size, piece.Color, piece.PassThroughPlayer,
                    piece.Target, piece.LinkedPiece, item.Rotation, piece.ObjectId, item.MoveSpeed);
                MatchWorldSize(piece.transform, item.Size);
                if (piece.Kind == PrototypeLevelPieceKind.MovingPlatform)
                {
                    var target = piece.Target;
                    target.position = new Vector3(item.Destination.x, item.Destination.y, target.position.z);
                    EditorUtility.SetDirty(target);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                }
                if (piece.Kind == PrototypeLevelPieceKind.LockedDoor)
                {
                    var control = DoorSwitch(world, piece);
                    control.Configure(control.Kind, item.SwitchPosition, item.SwitchSize, control.Color, control.PassThroughPlayer,
                        control.Target, piece, item.SwitchRotation, control.ObjectId, control.MoveSpeed);
                    MatchWorldSize(control.transform, item.SwitchSize);
                    control.name = string.IsNullOrWhiteSpace(item.SwitchName) ? "창 스위치 · 연결된 문을 열기" : item.SwitchName;
                    control.gameObject.SetActive(item.SwitchEnabled);
                    Dirty(control);
                }
            }
            primary.gameObject.SetActive(item.Enabled);
            Dirty(primary);
        }

        private static void MatchWorldSize(Transform transform, Vector2 requested)
        {
            // A rotated, non-uniformly scaled parent makes parent.lossyScale alone
            // insufficient. Correct by the actual basis lengths after rotation.
            var actual = transform.lossyScale;
            if (!Finite(actual.x) || !Finite(actual.y) || Mathf.Abs(actual.x) < 0.0001f || Mathf.Abs(actual.y) < 0.0001f)
                throw new InvalidOperationException("부모 Transform의 배율이 0이거나 올바르지 않아 크기를 적용할 수 없습니다.");
            var local = transform.localScale;
            local.x *= requested.x / Mathf.Abs(actual.x);
            local.y *= requested.y / Mathf.Abs(actual.y);
            transform.localScale = local;
        }

        private static void Dirty(Component component)
        {
            EditorUtility.SetDirty(component);
            EditorUtility.SetDirty(component.transform);
            EditorUtility.SetDirty(component.gameObject);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component.gameObject);
        }

        private static PrototypeMapDraftItem Snapshot(PrototypeWorldAuthoring world, Component source)
        {
            var item = new PrototypeMapDraftItem
            {
                FeatureId = FeatureIdFor(source), Name = source.name, Position = source.transform.position,
                Rotation = source.transform.eulerAngles.z, Enabled = source.gameObject.activeSelf
            };
            if (source is PrototypeSpawnAuthoring spawn)
            {
                item.Size = spawn.AreaSize;
                item.Text = spawn.Text;
                item.EnemyType = spawn.EnemyType;
            }
            if (source is PrototypeLevelPieceAuthoring piece)
            {
                item.Size = piece.WorldSize;
                item.MoveSpeed = piece.MoveSpeed;
                if (piece.Kind == PrototypeLevelPieceKind.MovingPlatform)
                {
                    if (piece.Target == null || !BelongsTo(world, piece.Target)) throw new InvalidOperationException("이동 발판의 도착점이 없거나 스테이지 밖에 있습니다. 씬에서 연결을 복구하세요.");
                    if (piece.Target == piece.transform || piece.Target.IsChildOf(piece.transform) || piece.transform.IsChildOf(piece.Target)
                        || piece.Target.GetComponent<PrototypeSpawnAuthoring>() != null || piece.Target.GetComponent<PrototypeLevelPieceAuthoring>() != null)
                        throw new InvalidOperationException("도착점이 다른 기능 본체이거나 발판과 부모/자식 관계입니다. 독립된 도착점을 연결하세요.");
                    item.Destination = piece.Target.position;
                }
                if (piece.Kind == PrototypeLevelPieceKind.LockedDoor)
                {
                    var control = DoorSwitch(world, piece);
                    item.SwitchPosition = control.WorldPosition;
                    item.SwitchSize = control.WorldSize;
                    item.SwitchRotation = control.transform.eulerAngles.z;
                    item.SwitchName = control.name;
                    item.SwitchEnabled = control.gameObject.activeSelf;
                }
            }
            return item;
        }

        private static Component CanonicalSource(PrototypeWorldAuthoring world, Component source)
        {
            if (source == null || !BelongsTo(world, source)) throw new InvalidOperationException("현재 스테이지 아래의 기능만 가져올 수 있습니다.");
            if (source is Transform)
                source = (Component)source.GetComponent<PrototypeSpawnAuthoring>() ?? source.GetComponent<PrototypeLevelPieceAuthoring>();
            if (source is PrototypeLevelPieceAuthoring { Kind: PrototypeLevelPieceKind.DoorSwitch } control)
                source = control.LinkedPiece;
            if (source == null || !BelongsTo(world, source) || FeatureIdFor(source) == null)
                throw new InvalidOperationException("체크포인트·안내문·적·시작점·이동 발판·연결된 문과 스위치를 가져올 수 있습니다.");
            if (source is PrototypeLevelPieceAuthoring { Kind: PrototypeLevelPieceKind.LockedDoor } door) DoorSwitch(world, door);
            return source;
        }

        private static PrototypeLevelPieceAuthoring DoorSwitch(PrototypeWorldAuthoring world, PrototypeLevelPieceAuthoring door)
        {
            var controls = world.GetComponentsInChildren<PrototypeLevelPieceAuthoring>(true)
                .Where(p => p.Kind == PrototypeLevelPieceKind.DoorSwitch && p.LinkedPiece == door).ToArray();
            if (controls.Length != 1)
                throw new InvalidOperationException("문 하나에 연결된 스위치가 정확히 하나 필요합니다. 스위치가 없거나 여러 개이면 씬에서 연결을 먼저 정리하세요.");
            if (controls[0].transform.IsChildOf(door.transform) || door.transform.IsChildOf(controls[0].transform))
                throw new InvalidOperationException("문과 스위치가 서로의 자식입니다. 독립된 오브젝트로 분리하세요.");
            return controls[0];
        }

        private static IEnumerable<Object> AffectedObjects(PrototypeWorldAuthoring world, Component source)
        {
            yield return source;
            yield return source.transform;
            yield return source.gameObject;
            if (source is PrototypeLevelPieceAuthoring piece)
            {
                if (piece.Kind == PrototypeLevelPieceKind.MovingPlatform && piece.Target != null) yield return piece.Target;
                if (piece.Kind == PrototypeLevelPieceKind.LockedDoor)
                {
                    var control = DoorSwitch(world, piece);
                    yield return control;
                    yield return control.transform;
                    yield return control.gameObject;
                }
            }
        }

        private static string Fingerprint(PrototypeWorldAuthoring world, Component source)
        {
            var snapshot = Snapshot(world, source);
            snapshot.Id = "";
            var result = new StringBuilder(JsonUtility.ToJson(snapshot));
            foreach (var affected in AffectedObjects(world, source))
            {
                if (affected is Transform transform)
                {
                    result.Append('|').Append(Identity(transform.parent));
                    if (transform.parent != null) result.Append('|').Append(transform.parent.gameObject.activeInHierarchy);
                    // Parent changes can affect meaning even if XY has not changed.
                    for (int i = 0; i < 16; i++) result.Append(':').Append(transform.localToWorldMatrix[i].ToString("R", CultureInfo.InvariantCulture));
                }
                else if (affected is PrototypeLevelPieceAuthoring piece)
                {
                    result.Append('|').Append(piece.ObjectId).Append('|').Append(piece.Kind).Append('|').Append(piece.Color.ToString("F8"))
                        .Append('|').Append(piece.PassThroughPlayer).Append('|').Append(piece.MoveSpeed.ToString("R", CultureInfo.InvariantCulture))
                        .Append('|').Append(Identity(piece.Target)).Append('|').Append(Identity(piece.LinkedPiece));
                }
                else if (affected is PrototypeSpawnAuthoring spawn) result.Append('|').Append(spawn.SpawnId);
            }
            return Hash128.Compute(result.ToString()).ToString();
        }

        private Component Resolve(PrototypeWorldAuthoring world, PrototypeMapDraftItem item)
        {
            Component source = null;
            if (!string.IsNullOrEmpty(item.SourceGlobalId) && GlobalObjectId.TryParse(item.SourceGlobalId, out var global))
                source = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(global) as Component;
            if (source == null && item.SourceInstanceId != 0)
            {
                var candidate = EditorUtility.InstanceIDToObject(item.SourceInstanceId) as Component;
                if (candidate != null && (string.IsNullOrEmpty(item.SourceGlobalId) || PersistentId(candidate) == item.SourceGlobalId))
                    source = candidate;
            }
            return source != null && BelongsTo(world, source) ? source : null;
        }

        private void CheckBinding(PrototypeWorldAuthoring world)
        {
            if (world == null || !world.gameObject.scene.IsValid() || !world.gameObject.scene.isLoaded)
                throw new InvalidOperationException("열려 있는 씬의 스테이지 저작 루트가 필요합니다.");
            if (Items.Count == 0) return;
            if (StageId != world.StageId || ScenePath != world.gameObject.scene.path)
                throw new InvalidOperationException("다른 씬/스테이지의 초안입니다. 해당 씬으로 돌아가거나 초안을 비운 뒤 시작하세요.");
            bool sameWorld = !string.IsNullOrEmpty(worldGlobalId)
                ? worldGlobalId == PersistentId(world)
                : worldInstanceId == world.GetInstanceID() && sceneHandle == world.gameObject.scene.handle;
            if (!sameWorld)
                throw new InvalidOperationException("초안의 스테이지 원본을 찾을 수 없습니다. 저장하지 않은 씬을 다시 열었거나 원본이 교체되었습니다. 초안을 확인하고 비운 뒤 다시 가져오세요.");
        }

        private void Bind(PrototypeWorldAuthoring world)
        {
            if (Items.Count > 0) return;
            ScenePath = world.gameObject.scene.path;
            StageId = world.StageId;
            worldGlobalId = PersistentId(world);
            worldInstanceId = world.GetInstanceID();
            sceneHandle = world.gameObject.scene.handle;
        }

        private static bool BelongsTo(PrototypeWorldAuthoring world, Component item) =>
            item != null && item.gameObject.scene == world.gameObject.scene && item.transform.IsChildOf(world.transform)
            && item.GetComponentInParent<PrototypeWorldAuthoring>(true) == world;
        private static string StableId(Component source) => source is PrototypeSpawnAuthoring spawn ? spawn.SpawnId : source is PrototypeLevelPieceAuthoring piece ? piece.ObjectId : "";
        private static string PersistentId(Object value)
        {
            if (value == null) return "";
            var id = GlobalObjectId.GetGlobalObjectIdSlow(value);
            return id.targetObjectId != 0 && id.assetGUID.ToString() != "00000000000000000000000000000000" ? id.ToString() : "";
        }
        private static string Identity(Object value) => value == null ? "null" : PersistentId(value) is { Length: > 0 } id ? id : "session:" + value.GetInstanceID();
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(Vector2 value) => Finite(value.x) && Finite(value.y);
        private static bool Positive(Vector2 value) => Finite(value) && value.x >= 0.01f && value.y >= 0.01f;

        [CliCommand("prototype_map_draft_self_test", "Test draft isolation, apply, conflicts and undo in a preview scene without touching the user's map or workbook.", Tags = new[] { "tests", "authoring" })]
        public static object SelfTest()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Edit mode required.");
            var original = SceneManager.GetActiveScene();
            bool wasDirty = original.isDirty;
            var preview = EditorSceneManager.NewPreviewScene();
            int checks = 0;
            void Require(bool pass, string name) { checks++; if (!pass) throw new InvalidOperationException("Draft test failed: " + name); }
            try
            {
                var root = new GameObject("Draft Test Only");
                SceneManager.MoveGameObjectToScene(root, preview);
                var world = root.AddComponent<PrototypeWorldAuthoring>();
                var session = new PrototypeMapDraftSession();
                var checkpoint = session.Add(world, "checkpoint", new Vector2(4f, 6f));
                checkpoint.Text = "초안 체크포인트";
                var platform = session.Add(world, "platform", new Vector2(8f, 5f));
                platform.Destination = new Vector2(18f, 9f);
                platform.MoveSpeed = 3.5f;
                platform.Size = new Vector2(4f, 0.5f);
                var door = session.Add(world, "door", new Vector2(24f, 6f));
                door.SwitchPosition = new Vector2(20f, 2f);
                door.SwitchSize = new Vector2(1.5f, 1.2f);
                Require(root.transform.childCount == 0 && world.GetComponentsInChildren<PrototypeSpawnAuthoring>(true).Length == 0, "Draft never creates scene objects");
                session = JsonUtility.FromJson<PrototypeMapDraftSession>(JsonUtility.ToJson(session));
                Require(session.Items.Count == 3 && session.Items[1].Destination == platform.Destination && session.Validate(world).Count == 0, "Persistence round trip");
                Require(session.Apply(world) == 3 && session.Items.Count == 0, "Apply entire batch and clear");
                Require(session.Apply(world) == 0 && root.transform.childCount == 3, "Repeated apply does not duplicate");
                var actualPlatform = world.GetComponentsInChildren<PrototypeLevelPieceAuthoring>().First(p => p.Kind == PrototypeLevelPieceKind.MovingPlatform);
                Require(Vector2.Distance(actualPlatform.Target.position, platform.Destination) < 0.001f && actualPlatform.MoveSpeed == 3.5f && actualPlatform.WorldSize == platform.Size, "Platform parameters");
                var actualDoor = world.GetComponentsInChildren<PrototypeLevelPieceAuthoring>().First(p => p.Kind == PrototypeLevelPieceKind.LockedDoor);
                Require(DoorSwitch(world, actualDoor).WorldPosition == door.SwitchPosition && DoorSwitch(world, actualDoor).WorldSize == door.SwitchSize, "Door switch linkage and settings");
                Undo.PerformUndo();
                Require(root.transform.childCount == 0 && session.Items.Count == 0, "Single Undo removes whole applied batch");
                Undo.PerformRedo();
                Require(root.transform.childCount == 3, "Single Redo restores whole batch");
                actualPlatform = world.GetComponentsInChildren<PrototypeLevelPieceAuthoring>().First(p => p.Kind == PrototypeLevelPieceKind.MovingPlatform);
                actualDoor = world.GetComponentsInChildren<PrototypeLevelPieceAuthoring>().First(p => p.Kind == PrototypeLevelPieceKind.LockedDoor);
                Require(Vector2.Distance(actualPlatform.Target.position, platform.Destination) < 0.001f && actualPlatform.WorldSize == platform.Size && actualPlatform.MoveSpeed == 3.5f
                    && DoorSwitch(world, actualDoor).WorldPosition == door.SwitchPosition, "Redo restores parameters and links");
                var actualCheckpoint = world.GetComponentsInChildren<PrototypeSpawnAuthoring>().Single();
                var originalPosition = actualCheckpoint.Position;
                session.Add(world, "tutorial", Vector2.one * -10f);
                var edit = session.Capture(world, actualCheckpoint);
                edit.Position += Vector2.up * 10f;
                edit.Text = "수정된 체크포인트";
                Require(actualCheckpoint.Position == originalPosition && actualCheckpoint.Text == "초안 체크포인트", "Existing edit is staged only");
                actualCheckpoint.transform.position += Vector3.right;
                var rejectedChildCount = root.transform.childCount;
                Require(session.Validate(world).Count > 0, "Source conflict detected");
                bool conflictRejected = false;
                try { session.Apply(world); }
                catch (InvalidOperationException) { conflictRejected = true; }
                Require(conflictRejected && root.transform.childCount == rejectedChildCount && session.Items.Count == 2, "Conflict rejects whole batch before creating earlier new item");
                actualCheckpoint.transform.position = originalPosition;
                session.Remove(session.Items.First(i => !i.IsExisting));
                Require(session.Validate(world).Count == 0 && session.Apply(world) == 1, "Existing apply after conflict resolved");
                Require(actualCheckpoint.Position == edit.Position && actualCheckpoint.Text == edit.Text, "Existing source changed without duplicate");
                Undo.PerformUndo();
                Require(actualCheckpoint.Position == originalPosition && actualCheckpoint.Text == "초안 체크포인트", "Existing edit atomic Undo");
                Undo.PerformRedo();
                Require(actualCheckpoint.Position == edit.Position, "Existing edit atomic Redo");
                session.Capture(world, actualCheckpoint);
                var copy = session.Duplicate(session.Items[0]);
                Require(!copy.IsExisting && session.Items.Count == 2 && copy.Id != session.Items[0].Id, "Duplicate is a new draft item");
                session.Remove(copy);
                session.Clear();
                Require(root.transform.childCount == 3 && session.Items.Count == 0, "Draft exclusion never deletes scene objects");
                var beforeRollback = actualCheckpoint.Position;
                session.Capture(world, actualCheckpoint).Position += Vector2.one * 9f;
                session.Add(world, "tutorial", Vector2.zero);
                bool rolledBack = false;
                try { session.ApplyInternal(world, applied => { if (applied == 2) throw new InvalidOperationException("Intentional test fault"); }); }
                catch (InvalidOperationException) { rolledBack = true; }
                Require(rolledBack && actualCheckpoint.Position == beforeRollback && root.transform.childCount == 3 && session.Items.Count == 2, "Failure rolls back new and existing changes atomically");
                session.Clear();
                root.transform.position = new Vector3(12f, 3f, 0f);
                root.transform.localScale = new Vector3(2f, 3f, 1f);
                root.transform.rotation = Quaternion.Euler(0f, 0f, 20f);
                var scaledDraft = session.Add(world, "platform", new Vector2(-4f, 8f));
                scaledDraft.Rotation = 30f;
                scaledDraft.Size = new Vector2(5f, 0.8f);
                scaledDraft.Name = "Scaled Parent Test";
                session.Apply(world);
                var scaledActual = world.GetComponentsInChildren<PrototypeLevelPieceAuthoring>().First(p => p.name == scaledDraft.Name);
                Require(Vector2.Distance(scaledActual.WorldPosition, scaledDraft.Position) < 0.001f && Vector2.Distance(scaledActual.WorldSize, scaledDraft.Size) < 0.001f && Mathf.Abs(Mathf.DeltaAngle(scaledActual.transform.eulerAngles.z, 30f)) < 0.001f, "World coordinates, rotation and size under scaled parent");
                Require(original == SceneManager.GetActiveScene() && original.isDirty == wasDirty, "Original scene unchanged");
                return new { passed = true, checks, isolatedPreviewScene = true, sceneSaved = false, workbookWritten = false };
            }
            finally
            {
                // Clear only this test's records. Never clear the user's global undo history.
                foreach (var root in preview.GetRootGameObjects())
                {
                    foreach (var component in root.GetComponentsInChildren<Component>(true))
                    {
                        if (component == null) continue;
                        Undo.ClearUndo(component);
                        Undo.ClearUndo(component.gameObject);
                    }
                }
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }
    }
}
