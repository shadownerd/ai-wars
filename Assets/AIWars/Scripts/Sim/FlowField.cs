using System;
using System.Collections.Generic;

namespace AIWars.Sim
{
    /// <summary>
    /// Multi-source Dijkstra over the grid. Sources are the cells of all enemy buildings;
    /// every other building cell is impassable. Following Parent[] from any cell walks the
    /// shortest path to the nearest enemy building. Diagonals are allowed only when both
    /// orthogonal neighbours are free (no squeezing between two buildings).
    /// </summary>
    public sealed class FlowField
    {
        public readonly int Width;
        public readonly int Height;
        public readonly float[] Dist;
        public readonly int[] Parent;   // index of the next cell toward a source; -1 = none / unreachable
        public readonly bool[] IsSource;

        private readonly MinHeap _heap;

        private static readonly int[] DX = { 1, -1, 0, 0, 1, 1, -1, -1 };
        private static readonly int[] DZ = { 0, 0, 1, -1, 1, -1, 1, -1 };
        private static readonly float[] COST = { 1f, 1f, 1f, 1f, 1.41421f, 1.41421f, 1.41421f, 1.41421f };

        public FlowField(int width, int height)
        {
            Width = width;
            Height = height;
            Dist = new float[width * height];
            Parent = new int[width * height];
            IsSource = new bool[width * height];
            _heap = new MinHeap(width * height * 2);
        }

        public int Index(int x, int z) => z * Width + x;
        public bool InBounds(int x, int z) => x >= 0 && z >= 0 && x < Width && z < Height;

        public void Compute(bool[] blocked, List<int> sources)
        {
            for (int i = 0; i < Dist.Length; i++) { Dist[i] = float.PositiveInfinity; Parent[i] = -1; IsSource[i] = false; }
            _heap.Clear();
            foreach (var s in sources)
            {
                Dist[s] = 0f;
                IsSource[s] = true;
                _heap.Push(s, 0f);
            }

            while (_heap.Count > 0)
            {
                _heap.Pop(out int cur, out float d);
                if (d > Dist[cur]) continue;
                int cx = cur % Width;
                int cz = cur / Width;
                for (int k = 0; k < 8; k++)
                {
                    int nx = cx + DX[k], nz = cz + DZ[k];
                    if (!InBounds(nx, nz)) continue;
                    int ni = Index(nx, nz);
                    if (blocked[ni]) continue;
                    if (k >= 4)
                    {
                        // corner cutting check
                        int a = Index(cx + DX[k], cz);
                        int b = Index(cx, cz + DZ[k]);
                        if (blocked[a] || blocked[b]) continue;
                    }
                    float nd = d + COST[k];
                    if (nd < Dist[ni])
                    {
                        Dist[ni] = nd;
                        Parent[ni] = cur;
                        _heap.Push(ni, nd);
                    }
                }
            }
        }

        private sealed class MinHeap
        {
            private int[] _items;
            private float[] _keys;
            public int Count;
            public MinHeap(int cap) { _items = new int[cap]; _keys = new float[cap]; }
            public void Clear() => Count = 0;
            public void Push(int item, float key)
            {
                if (Count == _items.Length)
                {
                    Array.Resize(ref _items, Count * 2);
                    Array.Resize(ref _keys, Count * 2);
                }
                int i = Count++;
                _items[i] = item; _keys[i] = key;
                while (i > 0)
                {
                    int p = (i - 1) / 2;
                    if (_keys[p] <= _keys[i]) break;
                    Swap(i, p); i = p;
                }
            }
            public void Pop(out int item, out float key)
            {
                item = _items[0]; key = _keys[0];
                Count--;
                if (Count > 0)
                {
                    _items[0] = _items[Count]; _keys[0] = _keys[Count];
                    int i = 0;
                    while (true)
                    {
                        int l = i * 2 + 1, r = l + 1, m = i;
                        if (l < Count && _keys[l] < _keys[m]) m = l;
                        if (r < Count && _keys[r] < _keys[m]) m = r;
                        if (m == i) break;
                        Swap(i, m); i = m;
                    }
                }
            }
            private void Swap(int a, int b)
            {
                (_items[a], _items[b]) = (_items[b], _items[a]);
                (_keys[a], _keys[b]) = (_keys[b], _keys[a]);
            }
        }
    }
}
