using UnityEngine;

namespace CRC3D3.PerfTweaks
{
    /// <summary>機能 1 つの BehaviourGate が、今止めている Behaviour の数</summary>
    internal sealed class BehaviourGateTally
    {
        public int DisabledCount;
    }

    /// <summary>機能が止める Behaviour 1 つ。その機能が止めた物だけを戻す</summary>
    internal sealed class BehaviourGate
    {
        public readonly Behaviour Target;
        private readonly BehaviourGateTally _tally;

        public BehaviourGate(Behaviour target, BehaviourGateTally tally)
        {
            Target = target;
            _tally = tally;
        }

        public bool DisabledByUs { get; private set; }

        /// <summary>有効なら止める。既に無効か破棄されていれば触らない</summary>
        public void Disable()
        {
            if (DisabledByUs || Target == null || !Target.enabled)
                return;
            Target.enabled = false;
            DisabledByUs = true;
            _tally.DisabledCount++;
        }

        /// <summary>この機能が止めていれば有効に戻す。破棄されていれば、止めた記録だけを消す</summary>
        public void Restore()
        {
            if (!DisabledByUs)
                return;
            DisabledByUs = false;
            _tally.DisabledCount--;
            if (Target != null)
                Target.enabled = true;
        }
    }
}
