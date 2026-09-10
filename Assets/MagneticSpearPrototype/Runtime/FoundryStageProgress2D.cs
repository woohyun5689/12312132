using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace MagneticSpearPrototype
{
    /// <summary>
    /// Ordered progress for this scene/session only. IDs are authored explicitly and
    /// compared exactly. Checkpoints and the campaign completion menu are independent.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FoundryStageProgress2D : MonoBehaviour
    {
        [Tooltip("진행 순서대로 고유한 스테이지 ID를 넣으세요. 대소문자와 공백을 그대로 구분합니다.")]
        public string[] orderedStageIds = Array.Empty<string>();
        public UnityEvent<string> onStageCleared = new UnityEvent<string>();
        public UnityEvent onProgressReset = new UnityEvent();

        private readonly HashSet<string> clearedStageIds = new HashSet<string>(StringComparer.Ordinal);
        private int completedStageCount;

        public event Action<string> StageCleared;
        public event Action ProgressReset;
        public int CompletedStageCount => completedStageCount;
        public int StageCount => orderedStageIds?.Length ?? 0;
        public string NextStageId => HasValidConfiguration && completedStageCount < StageCount
            ? orderedStageIds[completedStageCount] : null;

        public bool HasValidConfiguration
        {
            get
            {
                if (StageCount == 0 || completedStageCount > StageCount) return false;
                var uniqueIds = new HashSet<string>(StringComparer.Ordinal);
                for (int index = 0; index < StageCount; index++)
                {
                    string id = orderedStageIds[index];
                    if (string.IsNullOrWhiteSpace(id) || !uniqueIds.Add(id)) return false;
                    if (index < completedStageCount && !clearedStageIds.Contains(id)) return false;
                }
                return true;
            }
        }

        public bool IsStageCleared(string stageId) => stageId != null && clearedStageIds.Contains(stageId);

        /// <summary>Clears only the next authored ID. Duplicates/out-of-order IDs do not fire events.</summary>
        public bool TryClearStage(string stageId)
        {
            if (!HasValidConfiguration || completedStageCount >= StageCount ||
                !string.Equals(stageId, orderedStageIds[completedStageCount], StringComparison.Ordinal)) return false;
            clearedStageIds.Add(stageId);
            completedStageCount++;
            StageCleared?.Invoke(stageId);
            onStageCleared.Invoke(stageId);
            return true;
        }

        /// <summary>Explicitly starts a fresh run and re-locks subscribed gates, including opening gates.</summary>
        public void ResetProgress()
        {
            clearedStageIds.Clear();
            completedStageCount = 0;
            ProgressReset?.Invoke();
            onProgressReset.Invoke();
        }
    }
}
