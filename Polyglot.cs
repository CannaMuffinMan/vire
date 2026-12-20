using System;
using System.Collections.Generic;
using System.IO;

// Frontends lex, check, and lower a foreign language into Vire source.
// The interpreter and the host compilers then use the existing Vire pipeline.
public interface IVireLanguageFrontend
{
    string Name { get; }
    bool Matches(string path);
    string Lower(string source, string path);
}

public static class VireFrontends
{
    static readonly List<IVireLanguageFrontend> items = new List<IVireLanguageFrontend>();

    static VireFrontends()
    {
        Register(new TsJsFrontend());
    }

    public static void Register(IVireLanguageFrontend frontend)
    {
        if (frontend == null) throw new VireError("a language frontend is missing", 1);
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Name == frontend.Name)
                throw new VireError(frontend.Name + " is already registered", 1);
        }
        items.Add(frontend);
    }

    public static IVireLanguageFrontend Find(string path)
    {
        if (path == null) return null;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Matches(path)) return items[i];
        }
        return null;
    }

    public static bool IsForeign(string path)
    {
        return Find(path) != null;
    }

    public static bool IsModule(string path)
    {
        if (path == null) return false;
        if (path.EndsWith(".vire", StringComparison.OrdinalIgnoreCase)) return true;
        return IsForeign(path);
    }

    public static string Lower(string source, string path)
    {
        IVireLanguageFrontend frontend = Find(path);
        if (frontend == null) return source;
        if (source == null) source = "";
        return frontend.Lower(source, Display(path));
    }

    public static string Display(string path)
    {
        if (string.IsNullOrEmpty(path)) return "module";
        return path.Replace('\\', '/');
    }
}
