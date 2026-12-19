namespace DuneLauncher.Core;

public sealed record LoadOrderResult(IReadOnlyList<ModInfo> Order, IReadOnlyList<ModInfo> Cyclic);

public static class LoadOrder
{
    // Topological sort by requires, loadAfter and loadBefore (ids; ids not in the list are ignored). Ties go to
    // the folder name, so the same mods always give the same order. Mods caught in a cycle are returned in
    // Cyclic and left out of Order.
    public static LoadOrderResult Sort(IReadOnlyList<ModInfo> mods)
    {
        var byId = new Dictionary<string, ModInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mods) byId.TryAdd(m.Id, m);

        var succ = mods.ToDictionary(m => m, _ => new HashSet<ModInfo>());
        void Edge(ModInfo from, ModInfo to) { if (from != to) succ[from].Add(to); }
        foreach (var m in mods)
        {
            foreach (var r in m.Requires) if (byId.TryGetValue(r.Id, out var d)) Edge(d, m);
            foreach (var a in m.LoadAfter) if (byId.TryGetValue(a, out var d)) Edge(d, m);
            foreach (var b in m.LoadBefore) if (byId.TryGetValue(b, out var d)) Edge(m, d);
        }

        var indeg = mods.ToDictionary(m => m, _ => 0);
        foreach (var kv in succ) foreach (var t in kv.Value) indeg[t]++;

        var cmp = Comparer<ModInfo>.Create((a, b) => string.Compare(a.Folder, b.Folder, StringComparison.OrdinalIgnoreCase));
        var ready = new SortedSet<ModInfo>(mods.Where(m => indeg[m] == 0), cmp);
        var order = new List<ModInfo>();
        while (ready.Count > 0)
        {
            var next = ready.Min!;
            ready.Remove(next);
            order.Add(next);
            foreach (var t in succ[next]) if (--indeg[t] == 0) ready.Add(t);
        }

        // What is left is the cycle plus whatever hangs off it. Peel nodes with no remaining successors
        // until only nodes on a cycle (or between cycles) remain.
        var left = mods.Where(m => !order.Contains(m)).ToHashSet();
        for (bool peeled = true; peeled;)
        {
            peeled = false;
            foreach (var m in left.ToList())
                if (!succ[m].Any(left.Contains)) { left.Remove(m); peeled = true; }
        }
        var cyclic = left.OrderBy(m => m.Folder, StringComparer.OrdinalIgnoreCase).ToList();
        return new LoadOrderResult(order, cyclic);
    }
}
