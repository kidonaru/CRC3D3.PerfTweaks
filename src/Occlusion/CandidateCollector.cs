using System.Collections.Generic;
using System.Diagnostics;
using CrcRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 背景のルートの配下から、隠してよい MeshRenderer を数フレームに分けて集める。メインスレッドだけが使う
    /// </summary>
    internal sealed class CandidateCollector
    {
        private struct Entry
        {
            public Transform Transform;
            public bool Excluded;
        }

        private readonly Stack<Entry> _stack = new Stack<Entry>();
        private readonly Dictionary<int, bool> _movingRootByTransform = new Dictionary<int, bool>();
        private readonly HashSet<int> _movedRenderers = new HashSet<int>();
        private Dictionary<int, int> _indexById = new Dictionary<int, int>();
        private bool _matchesCurrent;

        /// <summary>集めたレンダラー。添字は下の一覧と揃う</summary>
        public readonly List<Renderer> Renderers = new List<Renderer>();

        /// <summary>集めたときのワールド AABB</summary>
        public readonly List<WorldBox> Boxes = new List<WorldBox>();

        /// <summary>今の表での添字。今の表に無ければ <see cref="CandidateCarryOver.NotInOldTable"/></summary>
        public readonly List<int> OldIndices = new List<int>();

        /// <summary>今の表に無かったときに使う記録（集めたときの shadowCastingMode）</summary>
        public readonly List<HideRecord> FreshRecords = new List<HideRecord>();

        /// <summary>集めている途中なら true</summary>
        public bool IsRunning { get; private set; }

        /// <summary>AABB が変わったので、動く物として以後の候補から外したレンダラーの数</summary>
        public int MovedRendererCount => _movedRenderers.Count;

        /// <summary>集め終えた候補が、並びまで含めて今の表と同じなら true。集め終えた後だけ意味を持つ</summary>
        public bool MatchesCurrent(OcclusionApplier current) => _matchesCurrent && Renderers.Count == current.Count;

        /// <summary>
        /// root の配下から集め始める。前の収集の途中なら捨てる。root は有効な GameObject であること
        /// </summary>
        public void Begin(GameObject root)
        {
            Cancel();
            IsRunning = true;
            _matchesCurrent = true;
            Renderers.Clear();
            Boxes.Clear();
            OldIndices.Clear();
            FreshRecords.Clear();
            _indexById.Clear();
            if (!root.activeInHierarchy)
                return;
            var rootTransform = root.transform;
            _stack.Push(new Entry
            {
                Transform = rootTransform,
                Excluded = OcclusionMovingObject.IsUnderMovingRoot(rootTransform.parent),
            });
        }

        /// <summary>
        /// 時刻 deadline（Stopwatch.GetTimestamp の値）まで集める。集め終えたら true を返し、結果は各一覧に入っている
        /// </summary>
        public bool Step(OcclusionApplier current, long deadline)
        {
            if (!IsRunning)
                return false;
            while (_stack.Count > 0)
            {
                if (Stopwatch.GetTimestamp() >= deadline)
                    return false;
                Visit(_stack.Pop(), current);
            }
            IsRunning = false;
            return true;
        }

        /// <summary>集めている途中なら捨てる</summary>
        public void Cancel()
        {
            _stack.Clear();
            IsRunning = false;
        }

        /// <summary>背景のルートが変わったときに、ルートの配下について控えた内容を消す</summary>
        public void ForgetRoot()
        {
            Cancel();
            _movingRootByTransform.Clear();
            _movedRenderers.Clear();
        }

        /// <summary>
        /// 集めたレンダラーの InstanceID → 添字の表を渡し、代わりに使い終えた表を受け取る。受け取った表は次の収集で使い回す
        /// </summary>
        public Dictionary<int, int> SwapIndexById(Dictionary<int, int> retired)
        {
            var collected = _indexById;
            _indexById = retired;
            return collected;
        }

        private void Visit(Entry entry, OcclusionApplier current)
        {
            var transform = entry.Transform;
            if (transform == null)
                return;
            var gameObject = transform.gameObject;
            // activeInHierarchy を候補ごとに読む形は採らない。非アクティブな親の配下を丸ごと辿ることになる
            if (!gameObject.activeSelf)
                return;

            var excluded = entry.Excluded || IsMovingRoot(transform, gameObject)
                || gameObject.TryGetComponent<Animator>(out _) || gameObject.TryGetComponent<FloorShadowActor>(out _);
            if (!excluded && gameObject.TryGetComponent<MeshRenderer>(out var renderer) && renderer.enabled)
                AddCandidate(renderer, current);

            for (var i = transform.childCount - 1; i >= 0; i--)
                _stack.Push(new Entry { Transform = transform.GetChild(i), Excluded = excluded });
        }

        private bool IsMovingRoot(Transform transform, GameObject gameObject)
        {
            var id = transform.GetInstanceID();
            if (!_movingRootByTransform.TryGetValue(id, out var moving))
            {
                moving = OcclusionMovingObject.IsMovingRoot(gameObject);
                _movingRootByTransform[id] = moving;
            }
            return moving;
        }

        private void AddCandidate(MeshRenderer renderer, OcclusionApplier current)
        {
            var id = renderer.GetInstanceID();
            if (_movedRenderers.Contains(id))
                return;

            var oldIndex = current.IndexOf(id);
            // 今の shadowCastingMode で判定する形は採らない。影だけ残して隠している物は ShadowsOnly になっていて、候補から漏れる
            var shadowMode = oldIndex != CandidateCarryOver.NotInOldTable
                ? (ShadowCastingMode)current.RecordAt(oldIndex).OriginalShadowMode
                : renderer.shadowCastingMode;
            if (shadowMode == ShadowCastingMode.ShadowsOnly)
                return;

            var bounds = renderer.bounds;
            var min = bounds.min;
            var max = bounds.max;
            var box = new WorldBox(min.x, min.y, min.z, max.x, max.y, max.z);
            if (oldIndex != CandidateCarryOver.NotInOldTable && !SameBox(current.BoxAt(oldIndex), box))
            {
                _movedRenderers.Add(id);
                _matchesCurrent = false;
                return;
            }

            if (oldIndex != Renderers.Count)
                _matchesCurrent = false;
            _indexById[id] = Renderers.Count;
            Renderers.Add(renderer);
            Boxes.Add(box);
            OldIndices.Add(oldIndex);
            FreshRecords.Add(new HideRecord
            {
                CastsShadows = shadowMode != ShadowCastingMode.Off,
                OriginalShadowMode = (int)shadowMode,
            });
        }

        private static bool SameBox(in WorldBox a, in WorldBox b)
            => a.MinX == b.MinX && a.MinY == b.MinY && a.MinZ == b.MinZ && a.MaxX == b.MaxX && a.MaxY == b.MaxY && a.MaxZ == b.MaxZ;
    }
}
