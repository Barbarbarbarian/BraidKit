namespace Sequentia.Analysis;

/// <summary>
/// Phylogenetic tree node.
/// Leaf nodes have a Label; internal nodes have Children.
/// </summary>
public class PhylogenyNode
{
    public string? Label { get; init; }
    public double BranchLength { get; set; }
    /// <summary>UPGMA cluster height (merge distance / 2). Leaves have Height 0.</summary>
    public double Height { get; set; }
    public List<PhylogenyNode> Children { get; init; } = [];

    public bool IsLeaf => Children.Count == 0;
}

/// <summary>
/// Format phylogeny inference via UPGMA (Unweighted Pair Group Method
/// with Arithmetic Mean) clustering on a distance matrix, with Newick
/// format output.
/// </summary>
public static class FormatPhylogeny
{
    /// <summary>
    /// Build a phylogenetic tree from a distance matrix using UPGMA clustering.
    /// </summary>
    public static PhylogenyNode BuildTree(double[,] distanceMatrix, string[] labels)
    {
        var n = distanceMatrix.GetLength(0);
        if (n != labels.Length)
            throw new ArgumentException("Matrix dimension must match label count.");

        if (n == 0) return new PhylogenyNode { Label = "empty" };
        if (n == 1) return new PhylogenyNode { Label = labels[0] };

        // Active clusters: each is a PhylogenyNode with a size (leaf count)
        var nodes = new PhylogenyNode[n];
        var sizes = new int[n];
        var active = new bool[n];
        var dist = new double[n, n];

        for (var i = 0; i < n; i++)
        {
            nodes[i] = new PhylogenyNode { Label = labels[i] };
            sizes[i] = 1;
            active[i] = true;
            for (var j = 0; j < n; j++)
                dist[i, j] = distanceMatrix[i, j];
        }

        var remaining = n;

        while (remaining > 1)
        {
            // Find closest pair of active clusters
            var minDist = double.MaxValue;
            var minI = -1;
            var minJ = -1;
            for (var i = 0; i < n; i++)
            {
                if (!active[i]) continue;
                for (var j = i + 1; j < n; j++)
                {
                    if (!active[j]) continue;
                    if (dist[i, j] < minDist)
                    {
                        minDist = dist[i, j];
                        minI = i;
                        minJ = j;
                    }
                }
            }

            // UPGMA merges clusters at height h = minDist/2. Each child's branch length is the
            // edge from the child up to this new node = h − child's own height. The new node's
            // own BranchLength (edge to its parent) is assigned when it is itself merged.
            var h = minDist / 2;
            // UPGMA assumes ultrametric distances; a non-ultrametric matrix can make h < child
            // height (a later merge lower than an earlier one). Clamp to 0 so Newick never
            // carries a negative (malformed) branch length.
            nodes[minI].BranchLength = Math.Max(0, h - nodes[minI].Height);
            nodes[minJ].BranchLength = Math.Max(0, h - nodes[minJ].Height);
            var newNode = new PhylogenyNode
            {
                Children = [nodes[minI], nodes[minJ]],
                Height = h
            };

            // UPGMA: update distances from new cluster to all other active clusters
            var sizeI = sizes[minI];
            var sizeJ = sizes[minJ];
            var totalSize = sizeI + sizeJ;

            for (var k = 0; k < n; k++)
            {
                if (!active[k] || k == minI || k == minJ) continue;
                dist[minI, k] = (sizeI * dist[minI, k] + sizeJ * dist[minJ, k]) / totalSize;
                dist[k, minI] = dist[minI, k];
            }

            // Replace i with merged node, deactivate j
            nodes[minI] = newNode;
            sizes[minI] = totalSize;
            active[minJ] = false;
            remaining--;
        }

        // Find the last active cluster (the root)
        for (var i = 0; i < n; i++)
            if (active[i])
                return nodes[i];

        return nodes[0];
    }

    /// <summary>
    /// Output the tree in Newick format: (A:0.1,(B:0.2,C:0.3):0.15);
    /// Branch lengths represent half the UPGMA merge distance.
    /// </summary>
    public static string ToNewick(PhylogenyNode root)
    {
        // The root has no parent, so it carries no branch length — emit children only.
        if (root.IsLeaf)
            return $"{EscapeLabel(root.Label)};";
        var children = string.Join(",", root.Children.Select(ToNewickChild));
        return $"({children});";
    }

    private static string ToNewickChild(PhylogenyNode node)
    {
        if (node.IsLeaf)
            return $"{EscapeLabel(node.Label)}:{node.BranchLength:F6}";
        var children = string.Join(",", node.Children.Select(ToNewickChild));
        return $"({children}):{node.BranchLength:F6}";
    }

    private static string EscapeLabel(string? label)
    {
        // Newick spec: labels can contain letters, digits, underscores.
        // Spaces and special chars should be quoted or replaced.
        if (string.IsNullOrEmpty(label)) return "_";
        return label.Replace(' ', '_')
                    .Replace("(", "[")
                    .Replace(")", "]")
                    .Replace(":", ".");
    }
}
