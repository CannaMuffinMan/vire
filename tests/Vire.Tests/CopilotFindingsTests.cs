using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

public class CopilotFindingsTests
{
    [Fact]
    public void F1_SelfExtendSnapshotsOriginalCount()
    {
        List<object> a = new List<object> { 1, 2 };
        Program.ExtendList(a, a, 100000, 1, 1);
        Assert.Equal(new object[] { 1, 2, 1, 2 }, a.ToArray());
    }

    [Fact]
    public void F2_LinuxOrdinaryFileLinkCountIsOne()
    {
        if (!OperatingSystem.IsLinux()) return;
        string dir = Path.Combine(Path.GetTempPath(), "vire-nlink-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "hello.vire"), "define main\n  say \"ok\"\nend\n");
            Assert.Equal(0, Program.Execute(new string[] { Path.Combine(dir, "hello.vire") }));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void F3_CompileNativeKeepsListExpressions()
    {
        string native = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "compile-native.vire"));
        int list = native.IndexOf("if k == \"[\"", StringComparison.Ordinal);
        Assert.True(list >= 0);
        string slice = native.Substring(list, 800);
        Assert.Contains("parseExpr with state, func", slice);
        Assert.DoesNotContain("form with state) != \"num\" and (form with state) != \"-\"", slice);
    }

    [Fact]
    public void F4_PathWalkCopiesBeforeNul()
    {
        string more = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "src", "rt-more-emit.vire"));
        int ok = more.IndexOf("pin with labels, \"path_ok\"", StringComparison.Ordinal);
        string slice = more.Substring(ok, 900);
        Assert.Contains("rt_alloc", slice);
        Assert.Contains("rt_memcpy", slice);
    }

    [Fact]
    public void F5_WriteTruncatesTheValidatedHandle()
    {
        string more = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "src", "rt-more-emit.vire"));
        Assert.Contains("iat_se", more);
        Assert.Contains("iat_sp", more);
        Assert.Contains("iat_mv", more);
        Assert.Contains("write_tmp_ok", more);
        Assert.Contains("write_tmp_build", more);
        Assert.DoesNotContain("72, 199, 68, 36, 32, 2, 0, 0, 0", more);
    }

    [Fact]
    public void F6_CrashFilterDoesNotCreateCrashRipFile()
    {
        string rt = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "src", "rt.vire"));
        int crash = rt.IndexOf("pin with labels, \"crash_filter\"", StringComparison.Ordinal);
        int next = rt.IndexOf("pin with labels, \"rt_push_int\"", crash);
        string slice = rt.Substring(crash, next - crash);
        Assert.Contains("crash_abs", slice);
        Assert.Contains("crash_ready", slice);
        Assert.Contains("1547656284", slice);
        Assert.DoesNotContain("crash_log_path", slice);
        Assert.Contains("iat_cf", slice);
        Assert.DoesNotContain("rt_bind_path", slice);
        Assert.DoesNotContain("rt_alloc", slice);
        Assert.Contains("72, 199, 68, 36, 32, 1, 0, 0, 0", slice);
        Assert.DoesNotContain("72, 199, 68, 36, 32, 2, 0, 0, 0", slice);
        Assert.Contains("iat_gs", slice);
        Assert.Contains("crash_code_msg", slice);
        Assert.Contains("crash_off_msg", slice);
        Assert.Contains("crash_dump_val", slice);
        Assert.Contains("crash_reenter", slice);
        Assert.DoesNotContain("crash-rip.txt", rt);
        int prep = rt.IndexOf("pin with labels, \"rt_crash_prepare\"", StringComparison.Ordinal);
        string prepSlice = rt.Substring(prep, crash - prep);
        Assert.Contains("rt_bind_path", prepSlice);
        Assert.Contains("iat_ga", prepSlice);
        Assert.Contains("data_dir_path", prepSlice);
        Assert.Contains("crash_abs", prepSlice);
    }

    [Fact]
    public void F4_F5_F6_WindowsOsRecipesArePresent()
    {
        string ps1 = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "tools", "native-sec-windows.ps1"));
        Assert.Contains("f4_double_read", ps1);
        Assert.Contains("f4_intern_section", ps1);
        Assert.Contains("f5_two_process_race", ps1);
        Assert.Contains("0/0 is a failed gate", ps1);
        Assert.Contains("Apply-SecWiden", ps1);
        Assert.Contains("iat_sl", ps1);
        Assert.Contains("3d9fc58", ps1);
        Assert.Contains("f5-slot.txt", ps1);
        Assert.Contains("Invoke-WidenJunctionRace", ps1);
        Assert.Contains("GetFinalPathNameByHandle", ps1);
        Assert.Contains("f_walk_then_open", ps1);
        Assert.Contains("f6_crash_pe", ps1);
        Assert.Contains("mklink /H", ps1);
        Assert.Contains("7c7c8ea3dcc4030ba8714fc2330d30b67f8d6867", ps1);
        Assert.Contains("do not let that become the function output", ps1);
        string lane = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "tools", "native-security-windows.ps1"));
        Assert.Contains("f4_vq_text", lane);
        Assert.Contains("MoveFileExA", lane);
        Assert.Contains("20261113", lane);
    }

    [Fact]
    public void F7_WindowsJunctionRecipeRequiresSandboxText()
    {
        string ps1 = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "tools", "native-sec-windows.ps1"));
        Assert.Contains("files stay inside the program folder", ps1);
        Assert.Contains("parent junction did not report sandbox error", ps1);
    }

    [Fact]
    public void F8_EmitU8WrapsToAnd255()
    {
        object[] nums = { 2147483648.0, 549755813888.0, 2147483649.0 };
        int[] want = { 0, 0, 1 };
        for (int i = 0; i < nums.Length; i++)
        {
            List<object> got = (List<object>)Program.ExtendList(
                new List<object>(),
                new List<object> { nums[i] },
                100000,
                1,
                1);
            Assert.Equal(want[i], Convert.ToInt32(got[0]));
            Console.WriteLine("f8_host_pass_after " + nums[i] + " -> " + Convert.ToInt32(got[0]));
        }
        Console.WriteLine("f8_host_pass_after list=[0, 0, 1]");
        string native = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "compile-native.vire"));
        Assert.Contains("emitOp with gen, [72, 185]", native);
        Assert.Contains("emitU64 with (gen at \"image\"), (whole with n)", native);
        Assert.DoesNotContain("emitOp with gen, [72, 199, 193]", native);
    }

    [Fact]
    public void F9_ApkWithoutAndroidToolsDoesNotWritePlainManifest()
    {
        string src = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "VireApk.cs"));
        Assert.DoesNotContain("PackZipSigned", src);
        Assert.Contains("aapt is not installed", src);
    }

    [Fact]
    public void F10_AndroidBuildDoesNotFallBackToHostClang()
    {
        string src = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "VireBuild.cs"));
        Assert.Contains("--target=aarch64-linux-android35", src);
        Assert.DoesNotContain("FindOnPath(OperatingSystem.IsWindows() ? \"clang.exe\" : \"clang\")", src);
    }

    [Fact]
    public void F11_NativeExtendSnapshotsSourceLength()
    {
        string more = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "src", "rt-more-emit.vire"));
        Assert.Contains("72, 139, 85, 240, 72, 139, 2, 72, 137, 69, 192", more);
        Assert.Contains("72, 139, 69, 232, 72, 59, 69, 192, 15, 141", more);
        int bloop = more.IndexOf("pin with labels, \"extend_bloop\"", StringComparison.Ordinal);
        Assert.True(bloop >= 0);
        string bslice = more.Substring(bloop, 420);
        Assert.Contains("72, 139, 85, 240, 72, 139, 82, 16, 68, 15, 182, 12, 2", bslice);
    }

    [Fact]
    public void F12_NativeExtendRejectsNonnumericExtra()
    {
        string more = File.ReadAllText(Path.Combine(DualMode.FindRoot(), "src", "rt-more-emit.vire"));
        int loop = more.IndexOf("pin with labels, \"extend_loop\"", StringComparison.Ordinal);
        string slice = more.Substring(loop, 500);
        Assert.Contains("extend_notnum", slice);
    }

    [Fact]
    public void F13_ArenaCheckUsesOneMegHeaderReserves()
    {
        string root = DualMode.FindRoot();
        string sh = File.ReadAllText(Path.Combine(root, "tools", "native-arena-check.sh"));
        Assert.Contains("poke32 with head, 224, 1048576", sh);
        Assert.Contains("poke32 with head, 240, 1048576", sh);
        Assert.Contains("! grep -q 'poke32 with head, 224, 33554432'", sh);
        Assert.Contains("! grep -q 'poke32 with head, 240, 33554432'", sh);
        string yml = File.ReadAllText(Path.Combine(root, ".github", "workflows", "check.yml"));
        Assert.Contains("native-arena-check.sh", yml);
        Assert.Contains("HardLinkCannotRewriteDepsLock", yml);
        Assert.Contains("HostCheckThenOpenToctouFailBeforePassAfter", yml);
        Assert.Contains("native-sec-emu-check.sh", yml);
        Assert.Contains("fetch-depth: 0", yml);
        string emu = File.ReadAllText(Path.Combine(root, "tools", "native-sec-emu-check.sh"));
        Assert.Contains("pip install --user -q unicorn", emu);
        string plantedRoot = Path.Combine(root, "data", "arena-plant-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(Path.Combine(plantedRoot, "src"));
        Directory.CreateDirectory(Path.Combine(plantedRoot, "tools"));
        File.Copy(Path.Combine(root, "src", "rt.vire"), Path.Combine(plantedRoot, "src", "rt.vire"));
        File.Copy(Path.Combine(root, "src", "rt-more.vire"), Path.Combine(plantedRoot, "src", "rt-more.vire"));
        File.Copy(Path.Combine(root, "src", "rt-env.vire"), Path.Combine(plantedRoot, "src", "rt-env.vire"));
        File.Copy(Path.Combine(root, "src", "rt-more-emit.vire"), Path.Combine(plantedRoot, "src", "rt-more-emit.vire"));
        File.Copy(Path.Combine(root, "compile-native.vire"), Path.Combine(plantedRoot, "compile-native.vire"));
        File.Copy(Path.Combine(root, "tools", "native-arena-check.sh"), Path.Combine(plantedRoot, "tools", "native-arena-check.sh"));
        string pe = File.ReadAllText(Path.Combine(root, "src", "pe.vire"));
        Assert.DoesNotContain("poke32 with head, 240, 33554432", pe);
        File.WriteAllText(Path.Combine(plantedRoot, "src", "pe.vire"),
            pe.Replace("poke32 with head, 240, 1048576", "poke32 with head, 240, 33554432"));
        try
        {
            System.Diagnostics.ProcessStartInfo info = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "bash",
                WorkingDirectory = plantedRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            info.Environment["NATIVE_ARENA_ROOT"] = plantedRoot;
            info.ArgumentList.Add(Path.Combine(root, "tools", "native-arena-check.sh"));
            System.Diagnostics.Process proc = System.Diagnostics.Process.Start(info);
            proc.WaitForExit(30000);
            Console.WriteLine("f13_fail_before planted_240_exit=" + proc.ExitCode);
            Assert.NotEqual(0, proc.ExitCode);
            Console.WriteLine("f13_pass_after check_forbids_240_33554432");
        }
        finally
        {
            try { Directory.Delete(plantedRoot, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void CrashAbsSkipDwordIsUncDosPrefixFailsOnB8b6971ThenPasses()
    {
        string root = DualMode.FindRoot();
        string rt = File.ReadAllText(Path.Combine(root, "src", "rt.vire"));
        int crash = rt.IndexOf("pin with labels, \"crash_filter\"", StringComparison.Ordinal);
        int next = rt.IndexOf("pin with labels, \"rt_push_int\"", crash);
        string slice = rt.Substring(crash, next - crash);
        Assert.Contains("1547656284", slice);
        Assert.DoesNotContain("1546666332", slice);
        var show = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "git",
            Arguments = "show b8b69712f2fb1fec46a7bdc74c1578254339177e:src/rt.vire",
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = System.Diagnostics.Process.Start(show);
        string old = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30000);
        Assert.Equal(0, proc.ExitCode);
        int oldCrash = old.IndexOf("pin with labels, \"crash_filter\"", StringComparison.Ordinal);
        int oldNext = old.IndexOf("pin with labels, \"rt_push_int\"", oldCrash);
        string oldSlice = old.Substring(oldCrash, oldNext - oldCrash);
        Assert.Contains("1546666332", oldSlice);
        Assert.DoesNotContain("1547656284", oldSlice);
    }

    [Fact]
    public void CrashLogCreateFileFlagsAreNormalFailsOnA1031adThenPasses()
    {
        string root = DualMode.FindRoot();
        string rt = File.ReadAllText(Path.Combine(root, "src", "rt.vire"));
        int crash = rt.IndexOf("pin with labels, \"crash_filter\"", StringComparison.Ordinal);
        int next = rt.IndexOf("pin with labels, \"rt_push_int\"", crash);
        string slice = rt.Substring(crash, next - crash);
        int flags = slice.IndexOf("199, 68, 36, 40", StringComparison.Ordinal);
        Assert.True(flags >= 0, "CreateFile dwFlagsAndAttributes");
        string afterFlags = slice.Substring(flags);
        Assert.Contains("emitU32 with image, 128", afterFlags);
        Assert.DoesNotContain("emitU32 with image, 2097280", afterFlags);
        var show = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "git",
            Arguments = "show a1031ad80ed19d053a624915970339b79ce4e0bb:src/rt.vire",
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = System.Diagnostics.Process.Start(show);
        string old = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30000);
        Assert.Equal(0, proc.ExitCode);
        int oldCrash = old.IndexOf("pin with labels, \"crash_filter\"", StringComparison.Ordinal);
        int oldNext = old.IndexOf("pin with labels, \"rt_push_int\"", oldCrash);
        string oldSlice = old.Substring(oldCrash, oldNext - oldCrash);
        Assert.Contains("emitU32 with image, 2097280", oldSlice);
        int oldFlags = oldSlice.IndexOf("199, 68, 36, 40", StringComparison.Ordinal);
        Assert.DoesNotContain("emitU32 with image, 128", oldSlice.Substring(oldFlags));
    }

    [Fact]
    public void CrashGprLoopIndexesWithR15FailsOnD21ed65ThenPasses()
    {
        string root = DualMode.FindRoot();
        string rt = File.ReadAllText(Path.Combine(root, "src", "rt.vire"));
        int crash = rt.IndexOf("pin with labels, \"crash_gpr_loop\"", StringComparison.Ordinal);
        int next = rt.IndexOf("pin with labels, \"crash_stk_loop\"", crash);
        string slice = rt.Substring(crash, next - crash);
        Assert.Contains("[66, 66, 15, 183, 4, 120, 76, 137, 226, 72, 1, 194, 76, 139, 2, 232]", slice);
        Assert.DoesNotContain("[66, 15, 183, 4, 120, 76, 137, 226, 72, 1, 194, 76, 139, 2, 232]", slice);
        var show = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "git",
            Arguments = "show d21ed650b6867cf9f29d7aa4aff0f6bc4df36c56:src/rt.vire",
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = System.Diagnostics.Process.Start(show);
        string old = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30000);
        Assert.Equal(0, proc.ExitCode);
        int oldCrash = old.IndexOf("pin with labels, \"crash_gpr_loop\"", StringComparison.Ordinal);
        int oldNext = old.IndexOf("pin with labels, \"crash_stk_loop\"", oldCrash);
        string oldSlice = old.Substring(oldCrash, oldNext - oldCrash);
        Assert.Contains("[15, 183, 4, 120, 76, 137, 226, 72, 1, 194, 76, 139, 2, 232]", oldSlice);
        Assert.DoesNotContain("[66, 15, 183, 4, 120,", oldSlice);
    }

    [Fact]
    public void CrashLogRipUsesDedicatedBufferMatchingStdout()
    {
        string root = DualMode.FindRoot();
        string rt = File.ReadAllText(Path.Combine(root, "src", "rt.vire"));
        int crash = rt.IndexOf("pin with labels, \"crash_filter\"", StringComparison.Ordinal);
        int next = rt.IndexOf("pin with labels, \"rt_push_int\"", crash);
        string slice = rt.Substring(crash, next - crash);
        Assert.Contains("crash_rip_hex", slice);
        int fill = slice.IndexOf("rt_hex_fill", StringComparison.Ordinal);
        string beforeFill = slice.Substring(0, fill);
        Assert.Contains("crash_rip_hex", beforeFill);
        int stdoutRip = slice.IndexOf("crash_rip_msg", StringComparison.Ordinal);
        int logRip = slice.LastIndexOf("crash_rip_msg", StringComparison.Ordinal);
        Assert.True(logRip > stdoutRip, "stdout then log rip writes");
        int afterStdoutRip = slice.IndexOf("[rbp-8]=EXCEPTION_RECORD", stdoutRip, StringComparison.Ordinal);
        string stdoutRipWrite = slice.Substring(stdoutRip, afterStdoutRip - stdoutRip);
        string logRipWrite = slice.Substring(logRip, slice.IndexOf("crash_off_msg", logRip) - logRip);
        Assert.Contains("crash_rip_hex", stdoutRipWrite);
        Assert.Contains("crash_rip_hex", logRipWrite);
        Assert.DoesNotContain("fixes, \"crash_hex\"", stdoutRipWrite);
        Assert.DoesNotContain("fixes, \"crash_hex\"", logRipWrite);
        var show = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "git",
            Arguments = "show d21ed650b6867cf9f29d7aa4aff0f6bc4df36c56:src/rt.vire",
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = System.Diagnostics.Process.Start(show);
        string old = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30000);
        Assert.Equal(0, proc.ExitCode);
        int oldCrash = old.IndexOf("pin with labels, \"crash_filter\"", StringComparison.Ordinal);
        int oldNext = old.IndexOf("pin with labels, \"rt_push_int\"", oldCrash);
        string oldSlice = old.Substring(oldCrash, oldNext - oldCrash);
        Assert.DoesNotContain("crash_rip_hex", oldSlice);
        int oldLogRip = oldSlice.LastIndexOf("crash_rip_msg", StringComparison.Ordinal);
        string oldLogRipWrite = oldSlice.Substring(oldLogRip, oldSlice.IndexOf("crash_off_msg", oldLogRip) - oldLogRip);
        Assert.Contains("fixes, \"crash_hex\"", oldLogRipWrite);
    }

    [Fact]
    public void EmitFixIfFailBeforePinIsUntaggedGc()
    {
        string root = DualMode.FindRoot();
        string head = File.ReadAllText(Path.Combine(root, "src", "rt-more-emit.vire"));
        Assert.Contains("rt_gc_mark_pin", head);
        Assert.Contains("rt_gc_fwd_one", head);
        var show = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "git",
            Arguments = "show 103f189e54630f11a127907a84b91faa1b59375c:src/rt-more.vire",
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = System.Diagnostics.Process.Start(show);
        string old = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30000);
        Assert.Equal(0, proc.ExitCode);
        Assert.DoesNotContain("rt_gc_mark_pin", old);
        Assert.DoesNotContain("rt_gc_fwd_one", old);
    }

    [Fact]
    public void EmitFixIfFixtureIndexesFuncs()
    {
        string root = DualMode.FindRoot();
        string cn = File.ReadAllText(Path.Combine(root, "tests", "native", "fixtures", "gc-tagged-walk", "compile-native.vire"));
        Assert.Contains("define indexFuncs with funcs", cn);
        Assert.Contains("define findFunc with gen, nm", cn);
        Assert.DoesNotContain("define findFunc with funcs, nm", cn);
        Assert.Contains("\"byName\": byName", cn);
    }

    [Fact]
    public void F6_CrashLogAndRipMatchOnWindowsPe()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string root = DualMode.FindRoot();
        string work = Path.Combine(root, "data", "f6-crash-pe", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(Path.Combine(work, "data"));
        try
        {
            File.Copy(Path.Combine(root, "samples", "hello.vire"), Path.Combine(work, "hello.vire"));
            string srcRel = Path.GetRelativePath(root, Path.Combine(work, "hello.vire")).Replace('\\', '/');
            string hexRel = Path.GetRelativePath(root, Path.Combine(work, "hello.hex")).Replace('\\', '/');
            DualMode.Proc compiled = DualMode.RunVire(root, new string[] { "compile-native.vire", srcRel, hexRel, "pe" }, root);
            Assert.True(compiled.Code == 0, DualMode.Norm(compiled.Out + " " + compiled.Err));
            byte[] pe = HexFileToBytes(root, hexRel);
            int at = PeEntryFileOffset(pe);
            int hit = -1;
            int i = at;
            while (i < pe.Length - 6)
            {
                if (pe[i] == 0x31 && pe[i + 1] == 0xC9 && pe[i + 2] == 0xFF && pe[i + 3] == 0x15)
                    break;
                if (pe[i] == 0xE8)
                    hit = i;
                i++;
            }
            Assert.True(hit >= 0, "call fn_main not found");
            byte[] patch = new byte[] { 0x48, 0x31, 0xC0, 0x48, 0x8B, 0x00 };
            Buffer.BlockCopy(patch, 0, pe, hit, patch.Length);
            string exe = Path.Combine(work, "hello-crash.exe");
            File.WriteAllBytes(exe, pe);
            ProcessStartInfo run = new ProcessStartInfo();
            run.FileName = exe;
            run.WorkingDirectory = work;
            run.RedirectStandardOutput = true;
            run.RedirectStandardError = true;
            run.UseShellExecute = false;
            using Process proc = Process.Start(run);
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            Assert.True(proc.WaitForExit(15000), "f6 pe timed out");
            string combined = stdout + stderr;
            Assert.Contains("crash code=", combined);
            Assert.Contains("crash rip=", combined);
            Assert.Contains("crash off=", combined);
            string logPath = Path.Combine(work, "data", "crash.log");
            Assert.True(File.Exists(logPath), "missing " + logPath + " stdout=" + combined);
            string log = File.ReadAllText(logPath);
            Assert.Contains("crash code=", log);
            Assert.Contains("crash rip=", log);
            Assert.Contains("crash off=", log);
            Match outRip = Regex.Match(combined, @"crash rip=([0-9A-Fa-f]+)");
            Match logRip = Regex.Match(log, @"crash rip=([0-9A-Fa-f]+)");
            Assert.True(outRip.Success && logRip.Success, combined + "\n" + log);
            Assert.Equal(outRip.Groups[1].Value, logRip.Groups[1].Value);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { }
        }
    }

    static int PeEntryFileOffset(byte[] pe)
    {
        int e = BitConverter.ToInt32(pe, 0x3C);
        short n = BitConverter.ToInt16(pe, e + 6);
        ushort soh = BitConverter.ToUInt16(pe, e + 20);
        int entryRva = BitConverter.ToInt32(pe, e + 24 + 16);
        int sec = e + 24 + soh;
        for (int i = 0; i < n; i++)
        {
            int off = sec + i * 40;
            int va = BitConverter.ToInt32(pe, off + 12);
            int vsz = BitConverter.ToInt32(pe, off + 8);
            int rp = BitConverter.ToInt32(pe, off + 20);
            int rs = BitConverter.ToInt32(pe, off + 16);
            int span = Math.Max(vsz, rs);
            if (entryRva >= va && entryRva < va + span)
                return rp + (entryRva - va);
        }
        throw new InvalidOperationException("PE entry RVA " + entryRva + " not in a section");
    }

    static byte[] HexFileToBytes(string root, string rel)
    {
        string hex = File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))).Trim();
        byte[] buf = new byte[hex.Length / 2];
        for (int i = 0; i < buf.Length; i++)
            buf[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return buf;
    }
}
