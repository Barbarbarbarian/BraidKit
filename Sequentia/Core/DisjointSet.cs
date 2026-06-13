namespace Sequentia.Core;

/// <summary>
/// Union-Find with path compression and union by rank.
/// Used by fuzzy clustering to group similar candidates into connected components.
/// </summary>
public sealed class DisjointSet
{
    private readonly int[] _parent;
    private readonly int[] _rank;

    public DisjointSet(int n)
    {
        _parent = new int[n];
        _rank = new int[n];
        for (var i = 0; i < n; i++) _parent[i] = i;
    }

    public int Find(int x)
    {
        while (_parent[x] != x)
        {
            _parent[x] = _parent[_parent[x]];
            x = _parent[x];
        }
        return x;
    }

    public void Union(int x, int y)
    {
        var rx = Find(x);
        var ry = Find(y);
        if (rx == ry) return;
        if (_rank[rx] < _rank[ry])
            _parent[rx] = ry;
        else if (_rank[rx] > _rank[ry])
            _parent[ry] = rx;
        else
        { _parent[ry] = rx; _rank[rx]++; }
    }

    public List<List<int>> GetGroups()
    {
        var groups = new Dictionary<int, List<int>>();
        for (var i = 0; i < _parent.Length; i++)
        {
            var root = Find(i);
            if (!groups.TryGetValue(root, out var list))
                groups[root] = list = [];
            list.Add(i);
        }
        return [.. groups.Values];
    }
}
