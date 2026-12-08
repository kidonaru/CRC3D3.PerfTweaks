using System;

namespace CRC3D3.PerfTweaks
{
    /// <summary>直近の決まった件数の所要時間を覚え、平均と最大を返す。記録しても割り当ては起きない</summary>
    public sealed class TickTimeWindow
    {
        private readonly float[] _samples;
        private int _next;
        private int _count;

        public TickTimeWindow(int capacity)
        {
            _samples = new float[capacity];
        }

        /// <summary>覚えている件数。容量を超えると古い順に捨てる</summary>
        public int Count => _count;

        public void Add(float milliseconds)
        {
            _samples[_next] = milliseconds;
            _next = (_next + 1) % _samples.Length;
            _count = Math.Min(_count + 1, _samples.Length);
        }

        /// <summary>覚えている値の平均。0 件なら 0</summary>
        public float Average
        {
            get
            {
                if (_count == 0)
                    return 0f;
                var sum = 0.0;
                for (var i = 0; i < _count; i++)
                    sum += _samples[i];
                return (float)(sum / _count);
            }
        }

        /// <summary>覚えている値の最大。0 件なら 0</summary>
        public float Max
        {
            get
            {
                var max = 0f;
                for (var i = 0; i < _count; i++)
                    max = Math.Max(max, _samples[i]);
                return max;
            }
        }

        public void Clear()
        {
            _next = 0;
            _count = 0;
        }
    }
}
