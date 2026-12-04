using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

static class VireTls
{
    const int ConnectTimeoutMs = 5000;
    const SslProtocols Tls12Plus = SslProtocols.Tls12 | SslProtocols.Tls13;
    static readonly object TrackedKeyLock = new object();
    static readonly HashSet<string> TrackedKeyLeaves = new HashSet<string>();
    static readonly List<X509Certificate2> HeldCerts = new List<X509Certificate2>();
    static readonly Dictionary<X509Certificate2, HashSet<string>> LiveCertPaths = new Dictionary<X509Certificate2, HashSet<string>>(CertIdentity.Instance);
    static readonly Dictionary<string, int> KeyPathRefs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<X509Certificate2, X509Certificate2> LiveOwners = new Dictionary<X509Certificate2, X509Certificate2>(CertIdentity.Instance);
    internal static string LastKeyDeleteNote = "";
    internal static string LastKeyCreateNote = "";
    static HashSet<string> ListenKeysBefore;
    static readonly HashSet<string> ListenAppearedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    [DllImport("ncrypt.dll", CharSet = CharSet.Unicode)]
    static extern int NCryptGetProperty(SafeHandle hObject, string pszProperty, byte[] pbOutput, int cbOutput, out int pcbResult, int dwFlags);

    internal static X509Certificate2 LoadPemPair(string certPath, string keyPath, int line, int column)
    {
        if (string.IsNullOrEmpty(certPath) || string.IsNullOrEmpty(keyPath))
            throw new VireError("tls_listen needs a certificate file and a key file", line, column);
        try
        {
            string certPem = File.ReadAllText(certPath);
            string keyPem = File.ReadAllText(keyPath);
            if (OperatingSystem.IsWindows())
                return LoadWindowsPemPair(certPem, keyPem);
            using (X509Certificate2 loaded = X509Certificate2.CreateFromPem(certPem, keyPem))
            {
                string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                byte[] pfx = loaded.Export(X509ContentType.Pfx, password);
                try { return LoadPkcs12ForListen(pfx, password); }
                finally { CryptographicOperations.ZeroMemory(pfx); }
            }
        }
        catch (VireError) { throw; }
        catch (Exception ex)
        {
            throw new VireError("could not load that tls certificate: " + ExceptionChain(ex), line, column);
        }
    }

    static string ExceptionChain(Exception ex)
    {
        StringBuilder sb = new StringBuilder();
        for (Exception e = ex; e != null; e = e.InnerException)
        {
            if (sb.Length > 0) sb.Append(" => ");
            string m = e.Message == null ? "" : e.Message.Replace("\r", " ").Replace("\n", " ");
            sb.Append(e.GetType().Name).Append(": ").Append(m);
        }
        return sb.ToString();
    }

    static X509Certificate2 LoadWindowsPemPair(string certPem, string keyPem)
    {
        // CreateFromPem(cert, key) persists a CNG file under %APPDATA%\Microsoft\Crypto\Keys
        // before any PFX reload. Import the key in memory, then load PKCS#12 once.
        return ImportPemThenPfx(certPem, keyPem);
    }

    static X509Certificate2 ImportPemThenPfx(string certPem, string keyPem)
    {
        using (X509Certificate2 pub = X509Certificate2.CreateFromPem(certPem))
        {
            using (RSA rsa = RSA.Create())
            {
                try
                {
                    rsa.ImportFromPem(keyPem);
                    using (X509Certificate2 withKey = pub.CopyWithPrivateKey(rsa))
                        return ExportAndReloadPfx(withKey);
                }
                catch (CryptographicException) { }
            }
            using (ECDsa ecdsa = ECDsa.Create())
            {
                ecdsa.ImportFromPem(keyPem);
                using (X509Certificate2 withKey = pub.CopyWithPrivateKey(ecdsa))
                    return ExportAndReloadPfx(withKey);
            }
        }
    }

    static X509Certificate2 ExportAndReloadPfx(X509Certificate2 withKey)
    {
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        byte[] pfx = withKey.Export(X509ContentType.Pfx, password);
        try { return LoadPkcs12ForListen(pfx, password); }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
            TrackCertificateKeys(withKey);
            DeleteImportedKey(withKey);
        }
    }

    internal static X509Certificate2 LoadPkcs12ForListen(byte[] pfx, string password)
    {
        X509KeyStorageFlags flags = X509KeyStorageFlags.Exportable;
        if (!OperatingSystem.IsWindows())
            flags |= X509KeyStorageFlags.EphemeralKeySet;
        if (ListenKeysBefore == null)
            ListenKeysBefore = SnapshotUserKeyFiles();
        X509Certificate2 loaded = X509CertificateLoader.LoadPkcs12(pfx, password, flags);
        TrackCertificateKeys(loaded);
        RememberAppearedKeys(ListenKeysBefore);
        RegisterLiveCert(loaded, loaded);
        return loaded;
    }

    internal static void ReleaseListenCertificate(X509Certificate2 cert)
    {
        if (cert == null) return;
        LastKeyDeleteNote = "";
        HashSet<string> mine = CollectCertKeyPaths(cert);
        List<X509Certificate2> extras = new List<X509Certificate2>();
        bool lastLive;
        HashSet<string> dropFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (TrackedKeyLock)
        {
            HashSet<string> liveMine;
            if (LiveCertPaths.TryGetValue(cert, out liveMine))
            {
                foreach (string path in liveMine)
                    mine.Add(path);
            }
            CollectReleaseGroupLocked(cert, mine, extras);
            for (int i = 0; i < extras.Count; i++)
            {
                foreach (string path in UnregisterLiveLocked(extras[i]))
                    dropFiles.Add(path);
            }
            foreach (string path in UnregisterLiveLocked(cert))
                dropFiles.Add(path);
            DropOrphanLiveLocked(dropFiles, extras);
            foreach (string path in mine)
            {
                int n;
                if (!KeyPathRefs.TryGetValue(path, out n) || n <= 0)
                    dropFiles.Add(path);
            }
            lastLive = LiveCertPaths.Count == 0;
        }
        for (int i = 0; i < extras.Count; i++)
        {
            X509Certificate2 held = extras[i];
            if (held == null || object.ReferenceEquals(held, cert)) continue;
            TrackCertificateKeys(held);
            if (OwnsDroppedKey(held, dropFiles))
                DeleteCngKeyMaterial(held);
            try { held.Dispose(); } catch (Exception) { }
        }
        TrackCertificateKeys(cert);
        if (OwnsDroppedKey(cert, dropFiles))
            DeleteCngKeyMaterial(cert);
        try { cert.Dispose(); } catch (Exception) { }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        DeleteSpecificKeyPaths(dropFiles);
        ForgetLeavesForPaths(dropFiles);
        DropUnreferencedAppearedKeys();
        if (!lastLive)
        {
            if (LastKeyDeleteNote.Length == 0)
                NoteDelete("ok");
            return;
        }
        HashSet<string> beforeKeys = ListenKeysBefore != null ? ListenKeysBefore : SnapshotUserKeyFiles();
        RememberAppearedKeys(beforeKeys);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Thread.Sleep(50);
        ForgetTrackedWindowsKeys();
        DeleteListenAppearedPaths();
        DeleteAppearedKeys(beforeKeys);
        HashSet<string> leftover = SnapshotUserKeyFiles();
        leftover.ExceptWith(beforeKeys);
        if (leftover.Count > 0)
        {
            Console.WriteLine("tls-dispose create=" + LastKeyCreateNote + " leftover=" + leftover.Count);
            DeleteAppearedKeys(beforeKeys);
            leftover = SnapshotUserKeyFiles();
            leftover.ExceptWith(beforeKeys);
        }
        if (leftover.Count == 0)
            ListenKeysBefore = null;
        if (LastKeyDeleteNote.Length == 0)
            NoteDelete("ok");
    }

    internal static void DeleteHandshakeAppearedKeys()
    {
        if (ListenKeysBefore == null) return;
        DropUnreferencedAppearedKeys();
        if (LiveCertCount() == 0)
            DeleteAppearedKeys(ListenKeysBefore);
    }

    static void HoldCert(X509Certificate2 cert, X509Certificate2 owner)
    {
        if (cert == null) return;
        TrackCertificateKeys(cert);
        if (ListenKeysBefore != null)
            RememberAppearedKeys(ListenKeysBefore);
        RegisterLiveCert(cert, owner);
        lock (TrackedKeyLock)
            HeldCerts.Add(cert);
    }

    internal static void CopyLiveMapCounts(out int liveCerts, out int keyRefs, out int held)
    {
        lock (TrackedKeyLock)
        {
            liveCerts = LiveCertPaths.Count;
            keyRefs = KeyPathRefs.Count;
            held = HeldCerts.Count;
        }
    }

    internal static string LiveMapDebug()
    {
        lock (TrackedKeyLock)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("live=").Append(LiveCertPaths.Count);
            sb.Append(" refs=").Append(KeyPathRefs.Count);
            sb.Append(" held=").Append(HeldCerts.Count);
            foreach (X509Certificate2 cert in LiveCertPaths.Keys)
            {
                X509Certificate2 owner;
                LiveOwners.TryGetValue(cert, out owner);
                HashSet<string> paths;
                LiveCertPaths.TryGetValue(cert, out paths);
                int n = paths == null ? 0 : paths.Count;
                bool self = object.ReferenceEquals(owner, cert);
                bool ownerLive = owner != null && LiveCertPaths.ContainsKey(owner);
                sb.Append(" [paths=").Append(n);
                sb.Append(" self=").Append(self ? "1" : "0");
                sb.Append(" ownerLive=").Append(ownerLive ? "1" : "0");
                sb.Append("]");
            }
            return sb.ToString();
        }
    }

    sealed class CertIdentity : IEqualityComparer<X509Certificate2>
    {
        internal static readonly CertIdentity Instance = new CertIdentity();
        public bool Equals(X509Certificate2 a, X509Certificate2 b)
        {
            return object.ReferenceEquals(a, b);
        }
        public int GetHashCode(X509Certificate2 c)
        {
            return c == null ? 0 : RuntimeHelpers.GetHashCode(c);
        }
    }

    static int LiveCertCount()
    {
        lock (TrackedKeyLock)
            return LiveCertPaths.Count;
    }

    static void RegisterLiveCert(X509Certificate2 cert, X509Certificate2 owner)
    {
        if (cert == null) return;
        HashSet<string> paths = CollectCertKeyPaths(cert);
        lock (TrackedKeyLock)
        {
            if (LiveCertPaths.ContainsKey(cert))
                return;
            LiveCertPaths[cert] = paths;
            LiveOwners[cert] = owner != null ? owner : cert;
            foreach (string path in paths)
            {
                int n;
                KeyPathRefs.TryGetValue(path, out n);
                KeyPathRefs[path] = n + 1;
            }
        }
    }

    static HashSet<string> UnregisterLiveLocked(X509Certificate2 cert)
    {
        HashSet<string> released = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> paths;
        if (cert == null || !LiveCertPaths.TryGetValue(cert, out paths))
            return released;
        LiveCertPaths.Remove(cert);
        LiveOwners.Remove(cert);
        foreach (string path in paths)
        {
            int n;
            if (!KeyPathRefs.TryGetValue(path, out n))
                continue;
            n--;
            if (n <= 0)
            {
                KeyPathRefs.Remove(path);
                released.Add(path);
            }
            else
                KeyPathRefs[path] = n;
        }
        return released;
    }

    static void CollectReleaseGroupLocked(X509Certificate2 cert, HashSet<string> mine, List<X509Certificate2> extras)
    {
        HashSet<X509Certificate2> seen = new HashSet<X509Certificate2>(CertIdentity.Instance);
        if (cert != null)
            seen.Add(cert);
        for (int i = HeldCerts.Count - 1; i >= 0; i--)
        {
            X509Certificate2 held = HeldCerts[i];
            if (held == null)
            {
                HeldCerts.RemoveAt(i);
                continue;
            }
            if (!BelongsToReleaseLocked(held, cert, mine))
                continue;
            if (seen.Add(held))
                extras.Add(held);
            HeldCerts.RemoveAt(i);
        }
        List<X509Certificate2> live = new List<X509Certificate2>(LiveCertPaths.Keys);
        for (int i = 0; i < live.Count; i++)
        {
            X509Certificate2 other = live[i];
            if (other == null || !seen.Add(other))
                continue;
            if (BelongsToReleaseLocked(other, cert, mine))
                extras.Add(other);
        }
    }

    static void DropOrphanLiveLocked(HashSet<string> dropFiles, List<X509Certificate2> extras)
    {
        List<X509Certificate2> live = new List<X509Certificate2>(LiveCertPaths.Keys);
        for (int i = 0; i < live.Count; i++)
        {
            X509Certificate2 other = live[i];
            if (other == null || !LiveCertPaths.ContainsKey(other))
                continue;
            X509Certificate2 owner;
            LiveOwners.TryGetValue(other, out owner);
            bool ownerLive = owner != null && LiveCertPaths.ContainsKey(owner);
            if (ownerLive)
                continue;
            for (int h = HeldCerts.Count - 1; h >= 0; h--)
            {
                if (object.ReferenceEquals(HeldCerts[h], other))
                    HeldCerts.RemoveAt(h);
            }
            bool listed = false;
            for (int e = 0; e < extras.Count; e++)
            {
                if (object.ReferenceEquals(extras[e], other))
                    listed = true;
            }
            if (!listed)
                extras.Add(other);
            foreach (string path in UnregisterLiveLocked(other))
                dropFiles.Add(path);
        }
    }

    static bool BelongsToReleaseLocked(X509Certificate2 held, X509Certificate2 cert, HashSet<string> mine)
    {
        if (held == null || cert == null)
            return false;
        if (object.ReferenceEquals(held, cert))
            return true;
        X509Certificate2 owner;
        if (LiveOwners.TryGetValue(held, out owner) && owner != null)
            return object.ReferenceEquals(owner, cert);
        HashSet<string> theirs;
        if (LiveCertPaths.TryGetValue(held, out theirs) && (theirs == null || theirs.Count == 0))
            return true;
        return SharesLiveKeys(held, mine);
    }

    static void DropUnreferencedAppearedKeys()
    {
        if (ListenKeysBefore == null)
            return;
        RememberAppearedKeys(ListenKeysBefore);
        HashSet<string> drop = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (TrackedKeyLock)
        {
            foreach (string path in ListenAppearedPaths)
            {
                int n;
                if (KeyPathRefs.TryGetValue(path, out n) && n > 0)
                    continue;
                drop.Add(path);
            }
            foreach (string path in drop)
                ListenAppearedPaths.Remove(path);
        }
        DeleteSpecificKeyPaths(drop);
    }

    static bool SharesLiveKeys(X509Certificate2 held, HashSet<string> mine)
    {
        if (held == null || mine == null || mine.Count == 0)
            return false;
        HashSet<string> theirs;
        if (LiveCertPaths.TryGetValue(held, out theirs))
        {
            foreach (string path in theirs)
            {
                if (mine.Contains(path))
                    return true;
            }
            return false;
        }
        return false;
    }

    static bool OwnsDroppedKey(X509Certificate2 cert, HashSet<string> dropFiles)
    {
        if (cert == null || dropFiles == null || dropFiles.Count == 0)
            return false;
        foreach (string path in CollectCertKeyPaths(cert))
        {
            if (dropFiles.Contains(path))
                return true;
        }
        return false;
    }

    static HashSet<string> CollectCertKeyPaths(X509Certificate2 cert)
    {
        HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (cert == null || !OperatingSystem.IsWindows())
            return paths;
        try
        {
            using (RSA rsa = cert.GetRSAPrivateKey())
            {
                RSACng cng = rsa as RSACng;
                if (cng != null && cng.Key != null)
                    AddCngKeyPaths(cng.Key, paths);
            }
            using (ECDsa ecdsa = cert.GetECDsaPrivateKey())
            {
                ECDsaCng ec = ecdsa as ECDsaCng;
                if (ec != null && ec.Key != null)
                    AddCngKeyPaths(ec.Key, paths);
            }
        }
        catch (CryptographicException) { }
        catch (PlatformNotSupportedException) { }
        return paths;
    }

    static void AddCngKeyPaths(CngKey key, HashSet<string> paths)
    {
        if (key == null || paths == null)
            return;
        RememberCngIdentity(key);
        try { AddMatchingKeyFiles(key.UniqueName, paths); } catch (CryptographicException) { }
        try { AddMatchingKeyFiles(key.KeyName, paths); } catch (CryptographicException) { }
        AddMatchingKeyFiles(NcryptProperty(key, "Unique Name"), paths);
        AddMatchingKeyFiles(NcryptProperty(key, "Name"), paths);
    }

    static void AddMatchingKeyFiles(string name, HashSet<string> paths)
    {
        if (string.IsNullOrEmpty(name) || paths == null)
            return;
        foreach (string path in EnumerateMatchingKeyFiles(name))
            paths.Add(path);
    }

    static void DeleteSpecificKeyPaths(HashSet<string> paths)
    {
        if (paths == null || paths.Count == 0)
            return;
        lock (TrackedKeyLock)
        {
            foreach (string path in paths)
                ListenAppearedPaths.Remove(path);
        }
        foreach (string path in paths)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                continue;
            for (int n = 0; n < 4; n++)
            {
                try
                {
                    File.Delete(path);
                    if (!File.Exists(path))
                    {
                        NoteDelete("ok:" + Path.GetFileName(path));
                        break;
                    }
                }
                catch (Exception ex)
                {
                    if (n == 3)
                        NoteDelete(ex.GetType().Name + ":" + Path.GetFileName(path));
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(50);
            }
        }
    }

    static void ForgetLeavesForPaths(HashSet<string> paths)
    {
        if (paths == null)
            return;
        foreach (string path in paths)
        {
            string leaf = Path.GetFileName(path);
            if (string.IsNullOrEmpty(leaf))
                continue;
            lock (TrackedKeyLock)
                TrackedKeyLeaves.Remove(leaf);
            TryDeleteCng(leaf, true);
            TryDeleteCng(leaf, false);
            TryDeleteKeyFile(leaf, false);
        }
    }

    internal static void TrackCertificateKeys(X509Certificate2 cert)
    {
        if (cert == null || !OperatingSystem.IsWindows()) return;
        try
        {
            using (RSA rsa = cert.GetRSAPrivateKey())
            {
                RSACng cng = rsa as RSACng;
                if (cng != null && cng.Key != null)
                {
                    RememberCngIdentity(cng.Key);
                    try { RememberKeyLeaf(cng.Key.UniqueName); } catch (CryptographicException) { }
                    try { RememberKeyLeaf(cng.Key.KeyName); } catch (CryptographicException) { }
                }
            }
            using (ECDsa ecdsa = cert.GetECDsaPrivateKey())
            {
                ECDsaCng ec = ecdsa as ECDsaCng;
                if (ec != null && ec.Key != null)
                {
                    RememberCngIdentity(ec.Key);
                    try { RememberKeyLeaf(ec.Key.UniqueName); } catch (CryptographicException) { }
                    try { RememberKeyLeaf(ec.Key.KeyName); } catch (CryptographicException) { }
                }
            }
        }
        catch (CryptographicException) { }
        catch (PlatformNotSupportedException) { }
    }

    internal static void RememberAppearedKeyFile(string path)
    {
        RememberKeyLeaf(path);
    }

    internal static string[] CopyTrackedKeyLeaves()
    {
        lock (TrackedKeyLock)
        {
            string[] leaves = new string[TrackedKeyLeaves.Count];
            TrackedKeyLeaves.CopyTo(leaves);
            return leaves;
        }
    }

    static void RememberAppearedPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        lock (TrackedKeyLock)
            ListenAppearedPaths.Add(path);
    }

    static void RememberCngIdentity(CngKey key)
    {
        if (key == null) return;
        RememberNcryptProperty(key, "Unique Name");
        RememberNcryptProperty(key, "Name");
        try
        {
            string unique = key.UniqueName;
            RememberKeyLeaf(unique);
            NoteCreate(unique);
        }
        catch (CryptographicException) { }
        try { RememberKeyLeaf(key.KeyName); } catch (CryptographicException) { }
    }

    static void RememberNcryptProperty(CngKey key, string property)
    {
        string value = NcryptProperty(key, property);
        if (string.IsNullOrEmpty(value)) return;
        RememberKeyLeaf(value);
        string leaf = Path.GetFileName(value.TrimEnd('\0'));
        if (string.IsNullOrEmpty(leaf)) return;
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string[] roots = new string[]
        {
            Path.Combine(roaming, "Microsoft", "Crypto", "Keys"),
            Path.Combine(local, "Microsoft", "Crypto", "Keys"),
            Path.Combine(common, "Microsoft", "Crypto", "Keys")
        };
        for (int i = 0; i < roots.Length; i++)
        {
            string path = Path.Combine(roots[i], leaf);
            if (File.Exists(path))
                RememberAppearedPath(path);
        }
    }

    static string NcryptProperty(CngKey key, string property)
    {
        if (key == null || string.IsNullOrEmpty(property) || !OperatingSystem.IsWindows()) return null;
        try
        {
            int needed;
            int st = NCryptGetProperty(key.Handle, property, null, 0, out needed, 0);
            if (needed < 2) return null;
            byte[] buf = new byte[needed];
            st = NCryptGetProperty(key.Handle, property, buf, buf.Length, out needed, 0);
            if (st != 0 || needed < 2) return null;
            return Encoding.Unicode.GetString(buf, 0, needed).TrimEnd('\0');
        }
        catch (Exception)
        {
            return null;
        }
    }

    static void DeleteListenAppearedPaths()
    {
        string[] paths;
        lock (TrackedKeyLock)
        {
            paths = new string[ListenAppearedPaths.Count];
            ListenAppearedPaths.CopyTo(paths);
            ListenAppearedPaths.Clear();
        }
        for (int i = 0; i < paths.Length; i++)
        {
            string path = paths[i];
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
            for (int n = 0; n < 4; n++)
            {
                try
                {
                    File.Delete(path);
                    if (!File.Exists(path))
                    {
                        NoteDelete("ok:" + Path.GetFileName(path));
                        break;
                    }
                }
                catch (Exception ex)
                {
                    if (n == 3)
                        NoteDelete(ex.GetType().Name + ":" + Path.GetFileName(path));
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(50);
            }
        }
    }

    static void RememberKeyLeaf(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        string leaf = Path.GetFileName(name);
        if (string.IsNullOrEmpty(leaf)) return;
        lock (TrackedKeyLock)
            TrackedKeyLeaves.Add(leaf);
    }

    static void ForgetTrackedWindowsKeys()
    {
        string[] leaves;
        lock (TrackedKeyLock)
        {
            leaves = new string[TrackedKeyLeaves.Count];
            TrackedKeyLeaves.CopyTo(leaves);
            TrackedKeyLeaves.Clear();
        }
        foreach (string leaf in leaves)
        {
            for (int n = 0; n < 4; n++)
            {
                TryDeleteCng(leaf, true);
                TryDeleteCng(leaf, false);
                TryDeleteKeyFile(leaf, false);
                string app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string path = Path.Combine(app, "Microsoft", "Crypto", "Keys", leaf);
                if (!File.Exists(path) && !KeyFileStillPresent(leaf)) break;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(50);
            }
            if (!KeyFileStillPresent(leaf))
            {
                if (LastKeyDeleteNote.Length == 0)
                    NoteDelete("ok");
            }
            else
                NoteDelete("leftover");
        }
    }

    static void NoteCreate(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return;
        if (LastKeyCreateNote.Length == 0)
            LastKeyCreateNote = msg;
        else if (LastKeyCreateNote.IndexOf(msg, StringComparison.Ordinal) < 0)
            LastKeyCreateNote = LastKeyCreateNote + ";" + msg;
    }

    static void NoteDelete(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return;
        if (LastKeyDeleteNote.Length == 0)
            LastKeyDeleteNote = msg;
        else if (LastKeyDeleteNote.IndexOf(msg, StringComparison.Ordinal) < 0)
            LastKeyDeleteNote = LastKeyDeleteNote + ";" + msg;
    }

    static HashSet<string> SnapshotUserKeyFiles()
    {
        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows()) return names;
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        AddKeySnapshot(names, Path.Combine(roaming, "Microsoft", "Crypto", "Keys"));
        AddKeySnapshot(names, Path.Combine(local, "Microsoft", "Crypto", "Keys"));
        AddKeySnapshot(names, Path.Combine(common, "Microsoft", "Crypto", "Keys"));
        return names;
    }

    static void AddKeySnapshot(HashSet<string> names, string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (string path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            names.Add(path);
    }

    static void RememberAppearedKeys(HashSet<string> before)
    {
        HashSet<string> now = SnapshotUserKeyFiles();
        foreach (string path in now)
        {
            if (!before.Contains(path))
            {
                RememberKeyLeaf(path);
                RememberAppearedPath(path);
            }
        }
    }

    static void DeleteAppearedKeys(HashSet<string> before)
    {
        HashSet<string> now = SnapshotUserKeyFiles();
        foreach (string path in now)
        {
            if (before.Contains(path)) continue;
            RememberKeyLeaf(path);
            bool gone = false;
            for (int n = 0; n < 4; n++)
            {
                try
                {
                    File.Delete(path);
                    gone = !File.Exists(path);
                    if (gone)
                    {
                        NoteDelete("ok:" + Path.GetFileName(path));
                        break;
                    }
                }
                catch (Exception ex)
                {
                    if (n == 3)
                        NoteDelete(ex.GetType().Name + ":" + Path.GetFileName(path));
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(50);
            }
            if (!gone && File.Exists(path))
            {
                try
                {
                    File.Delete(path);
                    NoteDelete("ok:" + Path.GetFileName(path));
                }
                catch (Exception ex)
                {
                    NoteDelete(ex.GetType().Name + ":" + Path.GetFileName(path));
                }
            }
        }
    }

    static bool KeyFileStillPresent(string leaf)
    {
        if (string.IsNullOrEmpty(leaf) || !OperatingSystem.IsWindows()) return false;
        foreach (string path in EnumerateMatchingKeyFiles(leaf))
        {
            if (File.Exists(path)) return true;
        }
        return false;
    }

    static void DeleteCngKeyMaterial(X509Certificate2 cert)
    {
        if (cert == null || !OperatingSystem.IsWindows()) return;
        try
        {
            using (RSA rsa = cert.GetRSAPrivateKey())
            {
                RSACng cng = rsa as RSACng;
                if (cng != null && cng.Key != null)
                {
                    RememberCngIdentity(cng.Key);
                    try
                    {
                        cng.Key.Delete();
                        NoteDelete("ok");
                    }
                    catch (CryptographicException ex)
                    {
                        NoteDelete(KeysetDoesNotExist(ex) ? "notfound" : ex.GetType().Name);
                    }
                }
            }
            using (ECDsa ecdsa = cert.GetECDsaPrivateKey())
            {
                ECDsaCng ec = ecdsa as ECDsaCng;
                if (ec != null && ec.Key != null)
                {
                    RememberCngIdentity(ec.Key);
                    try
                    {
                        ec.Key.Delete();
                        NoteDelete("ok");
                    }
                    catch (CryptographicException ex)
                    {
                        NoteDelete(KeysetDoesNotExist(ex) ? "notfound" : ex.GetType().Name);
                    }
                }
            }
        }
        catch (CryptographicException) { }
        catch (PlatformNotSupportedException) { }
    }

    static void DeleteImportedKey(X509Certificate2 cert)
    {
        string cngName;
        string cspName;
        bool machine;
        DeleteImportedKey(cert, out cngName, out cspName, out machine);
        if (cngName != null)
        {
            TryDeleteCng(cngName, true);
            TryDeleteCng(cngName, false);
        }
        if (cspName != null)
            TryDeleteCsp(cspName, machine);
    }

    static void DeleteImportedKey(X509Certificate2 cert, out string cngName, out string cspName, out bool machine)
    {
        cngName = null;
        cspName = null;
        machine = false;
        if (cert == null || !OperatingSystem.IsWindows()) return;
        DeleteNcryptKey(cert.Handle);
        try
        {
            using (RSA rsa = cert.GetRSAPrivateKey())
            {
                RSACng cng = rsa as RSACng;
                if (cng != null && cng.Key != null)
                {
                    try { machine = cng.Key.IsMachineKey; } catch (CryptographicException) { }
                    try { cngName = cng.Key.KeyName; } catch (CryptographicException) { }
                    string unique = null;
                    try { unique = cng.Key.UniqueName; } catch (CryptographicException) { }
                    RememberKeyLeaf(unique);
                    RememberKeyLeaf(cngName);
                    if (string.IsNullOrEmpty(cngName) && !string.IsNullOrEmpty(unique))
                        cngName = Path.GetFileName(unique);
                }
                RSACryptoServiceProvider csp = rsa as RSACryptoServiceProvider;
                if (csp != null)
                {
                    try
                    {
                        cspName = csp.CspKeyContainerInfo.KeyContainerName;
                        machine = csp.CspKeyContainerInfo.MachineKeyStore;
                    }
                    catch (CryptographicException) { }
                    try { csp.PersistKeyInCsp = false; } catch (CryptographicException) { }
                }
            }
            using (ECDsa ecdsa = cert.GetECDsaPrivateKey())
            {
                ECDsaCng ec = ecdsa as ECDsaCng;
                if (ec != null && ec.Key != null)
                {
                    try { if (cngName == null) cngName = ec.Key.KeyName; } catch (CryptographicException) { }
                    string unique = null;
                    try { unique = ec.Key.UniqueName; } catch (CryptographicException) { }
                    RememberKeyLeaf(unique);
                    RememberKeyLeaf(cngName);
                    if (string.IsNullOrEmpty(cngName) && !string.IsNullOrEmpty(unique))
                        cngName = Path.GetFileName(unique);
                }
            }
        }
        catch (CryptographicException) { }
        if (cngName != null)
        {
            TryDeleteCng(cngName, true);
            TryDeleteCng(cngName, false);
            ForgetPersistedKeyFile(cngName);
        }
    }

    static bool KeysetDoesNotExist(CryptographicException ex)
    {
        if (ex == null) return false;
        if ((uint)ex.HResult == 0x80090016u) return true;
        string m = ex.Message == null ? "" : ex.Message;
        return m.IndexOf("Keyset does not exist", StringComparison.OrdinalIgnoreCase) >= 0
            || m.IndexOf("NTE_BAD_KEYSET", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal static void DeleteNamedKeyIfPresent(string keyName)
    {
        if (string.IsNullOrEmpty(keyName) || !OperatingSystem.IsWindows()) return;
        try
        {
            using (CngKey opened = CngKey.Open(keyName, CngProvider.MicrosoftSoftwareKeyStorageProvider))
            {
                opened.Delete();
                NoteDelete("ok");
            }
        }
        catch (CryptographicException ex)
        {
            if (!KeysetDoesNotExist(ex))
                NoteDelete(ex.GetType().Name);
        }
    }

    static void TryDeleteCng(string name, bool machine)
    {
        if (string.IsNullOrEmpty(name) || !OperatingSystem.IsWindows()) return;
        CngKeyOpenOptions opt = machine ? CngKeyOpenOptions.MachineKey : CngKeyOpenOptions.None;
        string[] candidates = CngNameCandidates(name);
        bool opened = false;
        for (int i = 0; i < candidates.Length; i++)
        {
            string n = candidates[i];
            if (string.IsNullOrEmpty(n)) continue;
            try
            {
                using (CngKey key = CngKey.Open(n, CngProvider.MicrosoftSoftwareKeyStorageProvider, opt))
                {
                    key.Delete();
                    opened = true;
                    NoteDelete("ok");
                }
            }
            catch (CryptographicException ex)
            {
                if (!KeysetDoesNotExist(ex))
                    NoteDelete(ex.GetType().Name);
            }
        }
        foreach (string path in EnumerateMatchingKeyFiles(name))
        {
            string leaf = Path.GetFileName(path);
            try
            {
                using (CngKey key = CngKey.Open(leaf, CngProvider.MicrosoftSoftwareKeyStorageProvider, opt))
                {
                    key.Delete();
                    opened = true;
                    NoteDelete("ok");
                }
            }
            catch (CryptographicException ex)
            {
                if (!KeysetDoesNotExist(ex))
                {
                    try { File.Delete(path); NoteDelete("ok"); }
                    catch (Exception ex2) { NoteDelete(ex2.GetType().Name); }
                }
            }
        }
        if (!opened)
            TryDeleteKeyFile(name, false);
    }

    static string[] CngNameCandidates(string name)
    {
        string leaf = Path.GetFileName(name);
        if (string.IsNullOrEmpty(leaf)) leaf = name;
        string stripped = leaf.Trim('{', '}');
        return new string[] { name, leaf, stripped, "{" + stripped + "}" };
    }

    internal static void ForgetPersistedKeyFile(string name)
    {
        TryDeleteKeyFile(name, true);
    }

    static void TryDeleteKeyFile(string name)
    {
        TryDeleteKeyFile(name, false);
    }

    static void TryDeleteKeyFile(string name, bool failLoud)
    {
        if (string.IsNullOrEmpty(name) || !OperatingSystem.IsWindows()) return;
        Exception last = null;
        string lastPath = null;
        bool any = false;
        foreach (string path in EnumerateMatchingKeyFiles(name))
        {
            any = true;
            lastPath = path;
            try
            {
                File.Delete(path);
                NoteDelete("ok");
            }
            catch (Exception ex)
            {
                last = ex;
                NoteDelete(ex.GetType().Name);
                if (failLoud)
                    throw new InvalidOperationException("could not delete CNG key file " + path + ": " + ex.Message, ex);
            }
        }
        if (!any)
            NoteDelete("notfound");
        if (failLoud && lastPath != null && File.Exists(lastPath))
            throw new InvalidOperationException("CNG key file still present after Delete: " + lastPath + (last == null ? "" : (" (" + last.GetType().Name + ")")));
    }

    static IEnumerable<string> EnumerateMatchingKeyFiles(string name)
    {
        string leaf = Path.GetFileName(name);
        if (string.IsNullOrEmpty(leaf)) yield break;
        string stripped = leaf.Trim('{', '}');
        string app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string[] roots = new string[]
        {
            Path.Combine(app, "Microsoft", "Crypto", "Keys"),
            Path.Combine(local, "Microsoft", "Crypto", "Keys"),
            Path.Combine(common, "Microsoft", "Crypto", "Keys"),
            Path.Combine(common, "Microsoft", "Crypto", "SystemKeys"),
            Path.Combine(common, "Microsoft", "Crypto", "RSA", "MachineKeys"),
            Path.Combine(app, "Microsoft", "Crypto", "RSA")
        };
        string[] patterns = new string[] { leaf, "*" + leaf + "*", "*" + stripped + "*" };
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots)
        {
            if (!Directory.Exists(root)) continue;
            for (int p = 0; p < patterns.Length; p++)
            {
                string pat = patterns[p];
                if (string.IsNullOrEmpty(pat) || pat == "*" || pat == "**") continue;
                string[] files;
                try { files = Directory.GetFiles(root, pat, SearchOption.AllDirectories); }
                catch (Exception) { continue; }
                foreach (string path in files)
                {
                    if (seen.Add(path))
                        yield return path;
                }
            }
        }
    }

    static void TryDeleteCsp(string container, bool machine)
    {
        if (string.IsNullOrEmpty(container) || !OperatingSystem.IsWindows()) return;
        try
        {
            CspParameters p = new CspParameters();
            p.KeyContainerName = container;
            if (machine) p.Flags = CspProviderFlags.UseMachineKeyStore;
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(p))
                rsa.PersistKeyInCsp = false;
        }
        catch (CryptographicException) { }
    }

    internal static SslStream WrapServer(Stream inner, X509Certificate2 cert, int line)
    {
        if (inner.CanTimeout)
        {
            inner.ReadTimeout = ConnectTimeoutMs;
            inner.WriteTimeout = ConnectTimeoutMs;
        }
        SslStream ssl = new SslStream(inner, false);
        try
        {
            SslStreamCertificateContext ctx = SslStreamCertificateContext.Create(cert, additionalCertificates: null, offline: true);
            NoteCreate("SslStreamCertificateContext");
            TrackCertificateKeys(cert);
            if (ctx.TargetCertificate != null && !object.ReferenceEquals(ctx.TargetCertificate, cert))
            {
                HoldCert(ctx.TargetCertificate, cert);
                try
                {
                    using (RSA rsa = ctx.TargetCertificate.GetRSAPrivateKey())
                    {
                        RSACng cng = rsa as RSACng;
                        if (cng != null && cng.Key != null)
                            NoteCreate("SslStreamCertificateContext:" + cng.Key.UniqueName);
                    }
                }
                catch (CryptographicException) { }
            }
            if (ctx.IntermediateCertificates != null)
            {
                for (int i = 0; i < ctx.IntermediateCertificates.Count; i++)
                    HoldCert(ctx.IntermediateCertificates[i], cert);
            }
            SslServerAuthenticationOptions opts = new SslServerAuthenticationOptions
            {
                ServerCertificateContext = ctx,
                EnabledSslProtocols = Tls12Plus,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                ClientCertificateRequired = false,
                EncryptionPolicy = EncryptionPolicy.RequireEncryption
            };
            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    opts.CipherSuitesPolicy = new CipherSuitesPolicy(new TlsCipherSuite[]
                    {
                        TlsCipherSuite.TLS_AES_128_GCM_SHA256,
                        TlsCipherSuite.TLS_AES_256_GCM_SHA384,
                        TlsCipherSuite.TLS_CHACHA20_POLY1305_SHA256,
                        TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256,
                        TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384,
                        TlsCipherSuite.TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256,
                        TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
                        TlsCipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,
                        TlsCipherSuite.TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256
                    });
                }
                catch (PlatformNotSupportedException) { }
            }
            if (ListenKeysBefore == null)
                ListenKeysBefore = SnapshotUserKeyFiles();
            ssl.AuthenticateAsServer(opts);
            NoteCreate("AuthenticateAsServer");
            TrackCertificateKeys(cert);
            RememberAppearedKeys(ListenKeysBefore);
            X509Certificate loc = ssl.LocalCertificate;
            X509Certificate2 loc2 = loc as X509Certificate2;
            if (loc2 != null && !object.ReferenceEquals(loc2, cert))
                HoldCert(loc2, cert);
            return ssl;
        }
        catch (Exception)
        {
            try { ssl.Dispose(); } catch (Exception) { }
            throw new VireError("tls handshake failed", line);
        }
    }

    internal static int Connect(string host, object portObj, string name, string caPath, VireTcpTable table, string root, int line, int column)
    {
        if (host == null || name == null)
            throw new VireError("tls_connect needs a host, a port, a name, and a ca file", line, column);
        if (caPath == null)
            throw new VireError("tls_connect needs a host, a port, a name, and a ca file", line, column);
        if (name.Length < 1)
            throw new VireError("tls_connect needs a server name", line, column);
        int sock = VireNet.ConnectHost(host, portObj, table, line, column);
        try
        {
            Handshake(sock, name, caPath, 1, table, line, column);
            return sock;
        }
        catch
        {
            try { table.Close(sock, line, column); } catch (Exception) { }
            throw;
        }
    }

    internal static int Wrap(object handle, string name, string caPath, object checkHostObj, VireTcpTable table, int line, int column)
    {
        if (!(handle is int))
            throw new VireError("tls_wrap needs a connection, a name, a ca file, and a host check", line, column);
        if (name == null || caPath == null)
            throw new VireError("tls_wrap needs a connection, a name, a ca file, and a host check", line, column);
        if (name.Length < 1)
            throw new VireError("tls_connect needs a server name", line, column);
        int checkHost = 1;
        if (checkHostObj is int)
            checkHost = (int)checkHostObj;
        if (checkHost != 0 && checkHost != 1)
            throw new VireError("tls_wrap needs a connection, a name, a ca file, and a host check", line, column);
        int sock = (int)handle;
        table.Need(sock, line, column);
        Handshake(sock, name, caPath, checkHost, table, line, column);
        return sock;
    }

    static void Handshake(int sock, string name, string caPath, int checkHost, VireTcpTable table, int line, int column)
    {
        Socket socket = table.Need(sock, line, column);
        NetworkStream inner = new NetworkStream(socket, false);
        SslStream ssl = new SslStream(inner, false, null, null);
        try
        {
            SslClientAuthenticationOptions opts = new SslClientAuthenticationOptions
            {
                TargetHost = name,
                EnabledSslProtocols = Tls12Plus,
                EncryptionPolicy = EncryptionPolicy.RequireEncryption
            };
            if (caPath.Length == 0)
            {
                opts.CertificateRevocationCheckMode = X509RevocationMode.Online;
            }
            else
            {
                string caFile;
                try { caFile = File.ReadAllText(caPath); }
                catch (Exception) { throw new VireError("could not read that ca file", line, column); }
                X509Certificate2 ca = X509CertificateLoader.LoadCertificate(PemToDer(caFile, line, column));
                X509ChainPolicy policy = new X509ChainPolicy();
                policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                policy.CustomTrustStore.Add(ca);
                policy.RevocationMode = X509RevocationMode.NoCheck;
                opts.CertificateChainPolicy = policy;
                opts.CertificateRevocationCheckMode = X509RevocationMode.NoCheck;
            }
            if (checkHost == 0)
            {
                opts.RemoteCertificateValidationCallback = (sender, cert, chain, errors) =>
                {
                    return (errors & ~SslPolicyErrors.RemoteCertificateNameMismatch) == SslPolicyErrors.None;
                };
            }
            ssl.AuthenticateAsClient(opts);
            table.AttachTls(sock, ssl);
        }
        catch (VireError)
        {
            try { ssl.Dispose(); } catch (Exception) { }
            throw;
        }
        catch (Exception)
        {
            try { ssl.Dispose(); } catch (Exception) { }
            throw new VireError("tls handshake failed", line, column);
        }
    }

    static byte[] PemToDer(string pem, int line, int column)
    {
        const string begin = "-----BEGIN CERTIFICATE-----";
        const string end = "-----END CERTIFICATE-----";
        int a = pem.IndexOf(begin, StringComparison.Ordinal);
        int b = pem.IndexOf(end, StringComparison.Ordinal);
        if (a < 0 || b < 0 || b <= a)
            throw new VireError("that ca file is not a certificate", line, column);
        string b64 = pem.Substring(a + begin.Length, b - (a + begin.Length)).Replace("\r", "").Replace("\n", "").Replace(" ", "");
        try { return Convert.FromBase64String(b64); }
        catch (FormatException) { throw new VireError("that ca file is not a certificate", line, column); }
    }

    internal static int SendAll(object handle, object payload, VireTcpTable table, int line, int column)
    {
        SslStream tls = table.NeedTls(handle, line, column);
        string text = payload as string;
        if (text == null) throw new VireError("tls_send needs a connection and text", line, column);
        byte[] raw = new byte[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            int c = text[i];
            if (c > 255) throw new VireError("tls_send needs a connection and text", line, column);
            raw[i] = (byte)c;
        }
        try
        {
            tls.Write(raw, 0, raw.Length);
            tls.Flush();
            return raw.Length;
        }
        catch (Exception) { throw new VireError("tls handshake failed", line, column); }
    }

    internal static string RecvBound(object handle, object maxObj, VireTcpTable table, int line, int column)
    {
        SslStream tls = table.NeedTls(handle, line, column);
        if (!(maxObj is int)) throw new VireError("tls_recv needs a connection and a size", line, column);
        int max = (int)maxObj;
        if (max < 0) throw new VireError("tls_recv needs a connection and a size", line, column);
        if (max > 1000000) max = 1000000;
        if (max == 0) return "";
        byte[] buf = new byte[max];
        try
        {
            tls.ReadTimeout = ConnectTimeoutMs;
            int n = tls.Read(buf, 0, max);
            if (n <= 0) return "";
            char[] chars = new char[n];
            for (int i = 0; i < n; i++) chars[i] = (char)buf[i];
            return new string(chars);
        }
        catch (Exception) { throw new VireError("tls handshake failed", line, column); }
    }

    internal static object CloseHandle(object handle, VireTcpTable table, int line, int column)
    {
        table.CloseTls(handle, line, column);
        return null;
    }

    internal static string PeerCert(object handle, VireTcpTable table, int line, int column)
    {
        SslStream tls = table.NeedTls(handle, line, column);
        X509Certificate2 cert = tls.RemoteCertificate as X509Certificate2;
        if (cert == null && tls.RemoteCertificate != null)
            cert = new X509Certificate2(tls.RemoteCertificate);
        if (cert == null)
            throw new VireError("channel binding", line, column);
        byte[] der = cert.RawData;
        if (der == null || der.Length < 1)
            throw new VireError("channel binding", line, column);
        return VireSeal.FromBytes(der);
    }

    internal static string EndPoint(object derObj, int line, int column)
    {
        string der = derObj as string;
        if (der == null || der.Length < 1)
            throw new VireError("channel binding", line, column);
        byte[] raw;
        try { raw = VireSeal.ToBytes(der); }
        catch (VireError) { throw new VireError("channel binding", line, column); }
        byte[] hashed = Rfc5929EndPoint(raw);
        if (hashed == null || hashed.Length < 1)
            throw new VireError("channel binding", line, column);
        return VireSeal.FromBytes(hashed);
    }

    internal static byte[] Rfc5929EndPoint(byte[] der)
    {
        if (der == null || der.Length < 1) return null;
        HashAlgorithmName name = HashAlgorithmName.SHA256;
        try
        {
            X509Certificate2 cert = X509CertificateLoader.LoadCertificate(der);
            name = EndPointHash(cert.SignatureAlgorithm != null ? cert.SignatureAlgorithm.Value : "");
        }
        catch (CryptographicException) { }
        using (HashAlgorithm alg = HashFor(name))
            return alg.ComputeHash(der);
    }

    static HashAlgorithmName EndPointHash(string oid)
    {
        if (oid == "1.2.840.113549.1.1.12" || oid == "1.2.840.10045.4.3.3" || oid == "2.16.840.1.101.3.4.2.2")
            return HashAlgorithmName.SHA384;
        if (oid == "1.2.840.113549.1.1.13" || oid == "1.2.840.10045.4.3.4" || oid == "2.16.840.1.101.3.4.2.3")
            return HashAlgorithmName.SHA512;
        return HashAlgorithmName.SHA256;
    }

    static HashAlgorithm HashFor(HashAlgorithmName name)
    {
        if (name == HashAlgorithmName.SHA384) return SHA384.Create();
        if (name == HashAlgorithmName.SHA512) return SHA512.Create();
        return SHA256.Create();
    }

    const uint CryptAcquireOnlyNcrypt = 0x00040000;

    [DllImport("crypt32.dll", SetLastError = true)]
    static extern bool CryptAcquireCertificatePrivateKey(
        IntPtr pCertContext,
        uint dwFlags,
        IntPtr pvParameters,
        out IntPtr phCryptProvOrNCryptKey,
        out uint pdwKeySpec,
        out bool pfCallerFreeProvOrNCryptKey);

    [DllImport("ncrypt.dll")]
    static extern int NCryptDeleteKey(IntPtr hKey, uint dwFlags);

    static void DeleteNcryptKey(IntPtr certHandle)
    {
        if (certHandle == IntPtr.Zero || !OperatingSystem.IsWindows()) return;
        try
        {
            IntPtr hKey;
            uint spec;
            bool callerFree;
            if (!CryptAcquireCertificatePrivateKey(certHandle, CryptAcquireOnlyNcrypt, IntPtr.Zero, out hKey, out spec, out callerFree))
                return;
            if (hKey != IntPtr.Zero)
                NCryptDeleteKey(hKey, 0);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }
}

/// <summary>
/// Fail-closed TLS 1.2/1.3 record and handshake headers. SslStream still
/// owns the cryptographic handshake. This is the host-side framing gate.
/// </summary>
static class TlsWire
{
    public const int MaxRecord = 18432;

    public static int ParseRecord(byte[] buf, int len, out int type, out int version, out int recLen)
    {
        type = 0;
        version = 0;
        recLen = 0;
        if (buf == null || len < 5 || len > buf.Length) return -1;
        type = buf[0];
        if (type < 20 || type > 24) return -1;
        version = (buf[1] << 8) | buf[2];
        if (version < 0x0301 || version > 0x0304) return -1;
        recLen = (buf[3] << 8) | buf[4];
        if (recLen < 0 || recLen > MaxRecord) return -1;
        if (5 + recLen > len) return -1;
        return 5;
    }

    public static int ParseHandshake(byte[] buf, int recOff, int recLen, out int hsType, out int hsLen)
    {
        hsType = 0;
        hsLen = 0;
        if (buf == null || recOff < 0 || recLen < 4) return -1;
        if (recOff + 4 > buf.Length) return -1;
        hsType = buf[recOff];
        if (hsType > 24) return -1;
        hsLen = (buf[recOff + 1] << 16) | (buf[recOff + 2] << 8) | buf[recOff + 3];
        if (hsLen < 0 || 4 + hsLen > recLen) return -1;
        if (recOff + 4 + hsLen > buf.Length) return -1;
        return 4;
    }
}
