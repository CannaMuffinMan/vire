using System;

/// <summary>
/// AFL-style IL edge map. The instrumenter inserts Hit at each basic block.
/// </summary>
public static class IlCov
{
    public static readonly byte[] Map = new byte[65536];
    [ThreadStatic] static int Prev;

    public static void Hit(int loc)
    {
        loc &= 65535;
        Map[(loc ^ Prev) & 65535] = 1;
        Prev = loc >> 1;
    }

    public static int Count()
    {
        int n = 0;
        byte[] m = Map;
        for (int i = 0; i < m.Length; i++) if (m[i] != 0) n++;
        return n;
    }

    public static void Reset()
    {
        Array.Clear(Map, 0, Map.Length);
        Prev = 0;
    }
}
