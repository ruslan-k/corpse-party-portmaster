using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace CorpsePartyPatcher;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: CorpsePartyPatcher <ManagedDir>");
            return 1;
        }

        string managedDir = Path.GetFullPath(args[0]);
        if (!Directory.Exists(managedDir))
        {
            Console.Error.WriteLine($"Managed directory not found: {managedDir}");
            return 1;
        }

        PatchFirstpass(managedDir);
        PatchAssemblyCSharp(managedDir);
        PatchPostProcessing(managedDir);
        return 0;
    }

    private static AssemblyDefinition ReadAssembly(string path, string managedDir)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managedDir);
        return AssemblyDefinition.ReadAssembly(path, new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadWrite = false,
            InMemory = true,
        });
    }

    private static void SaveAssembly(AssemblyDefinition asm, string path)
    {
        string tmp = path + ".tmp";
        asm.Write(tmp);
        File.Move(tmp, path, overwrite: true);
    }

    private static void StubVoid(MethodDefinition m)
    {
        m.Body.Instructions.Clear();
        m.Body.ExceptionHandlers.Clear();
        m.Body.Variables.Clear();
        m.Body.GetILProcessor().Emit(OpCodes.Ret);
    }

    /// <summary>
    /// Stub GOG GalaxyManager & SteamManager in Assembly-CSharp-firstpass.dll so missing
    /// x86_64 desktop DLLs (GalaxyCSharpGlue.dll, steam_api64.dll) never throw at boot/exit.
    /// Keeps GalaxyManager.Awake() so GalaxyManager.Instance != null (GalaxyFullyInitialized == false).
    /// </summary>
    private static void PatchFirstpass(string managedDir)
    {
        string dllPath = Path.Combine(managedDir, "Assembly-CSharp-firstpass.dll");
        if (!File.Exists(dllPath))
            throw new FileNotFoundException("Assembly-CSharp-firstpass.dll not found", dllPath);

        using var asm = ReadAssembly(dllPath, managedDir);
        var mod = asm.MainModule;

        var galaxy = mod.GetType("GalaxyManager");
        if (galaxy != null)
        {
            int n = 0;
            foreach (var name in new[]
            {
                "OnEnable", "Update", "OnDisable", "OnApplicationQuit",
                "Init", "ShutdownAllFeatureClasses", "ListenersDispose", "ListenersInit"
            })
            {
                var m = galaxy.Methods.FirstOrDefault(x => x.Name == name && x.HasBody);
                if (m != null) { StubVoid(m); n++; }
            }
            Console.WriteLine($"[CorpsePartyPatcher] Stubbed {n} GalaxyManager methods (Awake kept for non-null Instance)");
        }

        var steam = mod.GetType("SteamManager");
        if (steam != null)
        {
            var getInit = steam.Methods.FirstOrDefault(x => x.Name == "get_Initialized" && x.HasBody);
            if (getInit != null)
            {
                getInit.Body.Instructions.Clear();
                getInit.Body.ExceptionHandlers.Clear();
                getInit.Body.Variables.Clear();
                var il = getInit.Body.GetILProcessor();
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ret);
                Console.WriteLine("[CorpsePartyPatcher] Patched SteamManager.Initialized -> false");
            }

            int n = 0;
            foreach (var name in new[] { "Awake", "OnEnable", "Update", "OnDestroy" })
            {
                var m = steam.Methods.FirstOrDefault(x => x.Name == name && x.HasBody);
                if (m != null) { StubVoid(m); n++; }
            }
            Console.WriteLine($"[CorpsePartyPatcher] Stubbed {n} SteamManager lifecycle methods");
        }

        SaveAssembly(asm, dllPath);
    }

    /// <summary>
    /// Patch Corpse Party (2021) gameplay/platform bugs in Assembly-CSharp.dll:
    /// 1) BackUpDataFunction.Initialization(): replace Windows AppData + "\\CorpseParty\\"
    ///    with Application.persistentDataPath + "/SaveData/" (clean exFAT saves, 0 $HOME leaks).
    /// 2) MovieCTRL.Other_Start(): use built-in VP8+Vorbis Linux clips (movie_linux / movie_linux_en)
    ///    instead of Windows H.264 clips.
    /// 3) PadInputCTRL.Call_KeyboardUpdate(): stub so Unity Android's gamepad->key synthesis
    ///    (L1->LeftShift, Start->Return) never double-triggers keyboard bindings.
    /// 4) PadInputCTRL.Call_JoystickUpdate(): read separate Android LT/RT trigger axes (x / y > 0.25f)
    ///    instead of Windows combined XInput axis (x > 0 / x < 0).
    /// 5) Strip Screen.SetResolution() call so ua_host / UA_RENDER_SIZE controls viewport cleanly.
    /// </summary>
    private static void PatchAssemblyCSharp(string managedDir)
    {
        string dllPath = Path.Combine(managedDir, "Assembly-CSharp.dll");
        if (!File.Exists(dllPath))
            throw new FileNotFoundException("Assembly-CSharp.dll not found", dllPath);

        string corePath = Path.Combine(managedDir, "UnityEngine.CoreModule.dll");
        using var asm = ReadAssembly(dllPath, managedDir);
        using var coreAsm = ReadAssembly(corePath, managedDir);
        var mod = asm.MainModule;

        // 1. BackUpDataFunction.Initialization(): redirect saves to Application.persistentDataPath + "/SaveData/"
        var backupType = mod.GetType("BackUpDataFunction");
        var backupInit = backupType?.Methods.FirstOrDefault(m => m.Name == "Initialization" && m.HasBody);
        var appType = coreAsm.MainModule.GetType("UnityEngine.Application");
        var getPersistDef = appType?.Methods.FirstOrDefault(m => m.Name == "get_persistentDataPath");
        if (backupInit != null && getPersistDef != null)
        {
            var getPersistRef = mod.ImportReference(getPersistDef);
            var ins = backupInit.Body.Instructions;
            bool fixedPath = false;
            for (int i = 1; i + 2 < ins.Count; i++)
            {
                if (ins[i].OpCode == OpCodes.Call &&
                    ins[i].Operand is MethodReference mr &&
                    mr.DeclaringType.Name == "Environment" && mr.Name == "GetFolderPath" &&
                    ins[i + 1].OpCode == OpCodes.Ldstr &&
                    ins[i + 1].Operand is string s && s.Contains("CorpseParty"))
                {
                    ins[i - 1].OpCode = OpCodes.Nop;
                    ins[i - 1].Operand = null;
                    ins[i].Operand = getPersistRef;
                    ins[i + 1].Operand = "/SaveData/";
                    fixedPath = true;
                    break;
                }
            }
            Console.WriteLine(fixedPath
                ? "[CorpsePartyPatcher] Redirected BackUpDataFunction.PC_Path -> Application.persistentDataPath + \"/SaveData/\""
                : "[CorpsePartyPatcher] Warning: BackUpDataFunction.PC_Path pattern not found");
        }

        // 2. MovieCTRL.Other_Start(): always select VP8+Vorbis movie_linux / movie_linux_en
        var movieType = mod.GetType("MovieCTRL");
        var movieStart = movieType?.Methods.FirstOrDefault(m => m.Name == "Other_Start" && m.HasBody);
        var vpField = movieType?.Fields.FirstOrDefault(f => f.Name == "m_VideoPlayer");
        var linuxField = movieType?.Fields.FirstOrDefault(f => f.Name == "movie_linux");
        var linuxEnField = movieType?.Fields.FirstOrDefault(f => f.Name == "movie_linux_en");
        if (movieStart != null && vpField != null && linuxField != null && linuxEnField != null)
        {
            var ins = movieStart.Body.Instructions;
            var setClipRef = ins.Select(x => x.Operand as MethodReference)
                .FirstOrDefault(mr => mr != null && mr.Name == "set_clip");
            int langIdx = -1;
            int enIdx = -1;
            for (int i = 0; i < ins.Count; i++)
            {
                if (langIdx < 0 && ins[i].OpCode == OpCodes.Ldsfld &&
                    ins[i].Operand is FieldReference fr && fr.Name == "Language")
                    langIdx = i;
                if (ins[i].OpCode == OpCodes.Ldfld &&
                    ins[i].Operand is FieldReference fr2 && fr2.Name == "movie_en")
                    enIdx = i;
            }
            if (langIdx >= 0 && enIdx >= 0 && setClipRef != null)
            {
                ins[enIdx].Operand = linuxEnField;
                var il = movieStart.Body.GetILProcessor();
                var anchor = ins[langIdx];
                il.InsertBefore(anchor, il.Create(OpCodes.Ldarg_0));
                il.InsertBefore(anchor, il.Create(OpCodes.Ldfld, vpField));
                il.InsertBefore(anchor, il.Create(OpCodes.Ldarg_0));
                il.InsertBefore(anchor, il.Create(OpCodes.Ldfld, linuxField));
                il.InsertBefore(anchor, il.Create(OpCodes.Callvirt, setClipRef));
                Console.WriteLine("[CorpsePartyPatcher] Switched MovieCTRL.Other_Start() -> VP8 movie_linux / movie_linux_en");
            }
        }

        // 3. PadInputCTRL.Call_KeyboardUpdate(): stub on handheld (prevents Android key synthesis conflicts)
        var padType = mod.GetType("PadInputCTRL");
        var kbmUpdate = padType?.Methods.FirstOrDefault(m => m.Name == "Call_KeyboardUpdate" && m.HasBody);
        if (kbmUpdate != null)
        {
            StubVoid(kbmUpdate);
            Console.WriteLine("[CorpsePartyPatcher] Stubbed PadInputCTRL.Call_KeyboardUpdate()");
        }

        // 4. PadInputCTRL.Call_JoystickUpdate(): separate Android LT/RT trigger axes (x > 0.25f / y > 0.25f)
        var joyUpdate = padType?.Methods.FirstOrDefault(m => m.Name == "Call_JoystickUpdate" && m.HasBody);
        var vec3Type = coreAsm.MainModule.GetType("UnityEngine.Vector3");
        var vec3YDef = vec3Type?.Fields.FirstOrDefault(f => f.Name == "y");
        if (joyUpdate != null && vec3YDef != null)
        {
            var vec3YRef = mod.ImportReference(vec3YDef);
            var ins = joyUpdate.Body.Instructions;
            int ltFixed = 0, rtFixed = 0;
            for (int i = 0; i + 3 < ins.Count; i++)
            {
                if (ins[i].OpCode == OpCodes.Ldflda &&
                    ins[i].Operand is FieldReference fr && fr.Name == "inputTriggerDirection" &&
                    ins[i + 1].OpCode == OpCodes.Ldfld &&
                    ins[i + 1].Operand is FieldReference fx && fx.Name == "x" &&
                    ins[i + 2].OpCode == OpCodes.Ldc_R4)
                {
                    if (ins[i + 3].OpCode == OpCodes.Ble_Un_S || ins[i + 3].OpCode == OpCodes.Ble_Un)
                    {
                        ins[i + 2].Operand = 0.25f;
                        ltFixed++;
                    }
                    else if (ins[i + 3].OpCode == OpCodes.Bge_Un_S || ins[i + 3].OpCode == OpCodes.Bge_Un)
                    {
                        ins[i + 1].Operand = vec3YRef;
                        ins[i + 2].Operand = 0.25f;
                        ins[i + 3].OpCode = ins[i + 3].OpCode == OpCodes.Bge_Un_S ? OpCodes.Ble_Un_S : OpCodes.Ble_Un;
                        rtFixed++;
                    }
                }
            }
            Console.WriteLine($"[CorpsePartyPatcher] Fixed Android separate LT/RT triggers in Call_JoystickUpdate (LT:{ltFixed}, RT:{rtFixed})");
        }

        // 5. NOP Screen.SetResolution(int, int, FullScreenMode, int) calls so ua_host / UA_RENDER_SIZE stays intact
        int resPatched = 0;
        foreach (var t in mod.Types)
        {
            foreach (var m in t.Methods.Where(x => x.HasBody))
            {
                var ins = m.Body.Instructions;
                for (int i = 4; i < ins.Count; i++)
                {
                    if (ins[i].OpCode == OpCodes.Call &&
                        ins[i].Operand is MethodReference mr &&
                        mr.DeclaringType.Name == "Screen" && mr.Name == "SetResolution" &&
                        mr.Parameters.Count == 4)
                    {
                        for (int k = i - 4; k <= i; k++)
                        {
                            ins[k].OpCode = OpCodes.Nop;
                            ins[k].Operand = null;
                        }
                        resPatched++;
                    }
                }
            }
        }
        Console.WriteLine($"[CorpsePartyPatcher] Locked Screen.SetResolution() ({resPatched} site(s)) to ua_host/UA_RENDER_SIZE");

        SaveAssembly(asm, dllPath);
    }

    /// <summary>
    /// Mali-G52 / Mali-G31 Post-Processing v2 optimizations:
    /// 1) Force BloomRenderer fastMode = true (4-tap mobile bloom).
    /// 2) Force m_Camera.allowMSAA = false in PostProcessLayer.InitLegacy().
    /// 3) Pin Dithering blue-noise texture index to 0.
    /// </summary>
    private static void PatchPostProcessing(string managedDir)
    {
        string dllPath = Path.Combine(managedDir, "Unity.Postprocessing.Runtime.dll");
        if (!File.Exists(dllPath))
            return;

        using var asm = ReadAssembly(dllPath, managedDir);
        bool modified = false;

        var rendererType = asm.MainModule.GetType("UnityEngine.Rendering.PostProcessing.BloomRenderer");
        var renderMethod = rendererType?.Methods.FirstOrDefault(m => m.Name == "Render" && m.HasBody);
        if (renderMethod != null)
        {
            var instrs = renderMethod.Body.Instructions;
            int replaced = 0;
            for (int i = 2; i < instrs.Count - 1; i++)
            {
                if (instrs[i].OpCode == OpCodes.Ldfld &&
                    instrs[i].Operand is FieldReference fr && fr.Name == "fastMode" &&
                    instrs[i + 1].OpCode == OpCodes.Call &&
                    instrs[i + 1].Operand is MethodReference mr && mr.Name == "op_Implicit" &&
                    instrs[i - 2].OpCode == OpCodes.Ldarg_0 &&
                    instrs[i - 1].OpCode == OpCodes.Call)
                {
                    instrs[i - 2].OpCode = OpCodes.Ldc_I4_1;
                    instrs[i - 2].Operand = null;
                    instrs[i - 1].OpCode = OpCodes.Nop; instrs[i - 1].Operand = null;
                    instrs[i].OpCode = OpCodes.Nop; instrs[i].Operand = null;
                    instrs[i + 1].OpCode = OpCodes.Nop; instrs[i + 1].Operand = null;
                    replaced++;
                    modified = true;
                }
            }
            if (replaced > 0)
                Console.WriteLine($"[CorpsePartyPatcher] Enabled mobile fastMode Bloom ({replaced} sites)");
        }

        string corePath = Path.Combine(managedDir, "UnityEngine.CoreModule.dll");
        var pplType = asm.MainModule.GetType("UnityEngine.Rendering.PostProcessing.PostProcessLayer");
        var initLegacy = pplType?.Methods.FirstOrDefault(m => m.Name == "InitLegacy" && m.HasBody);
        var camField = pplType?.Fields.FirstOrDefault(f => f.Name == "m_Camera");
        if (initLegacy != null && camField != null && File.Exists(corePath) &&
            !initLegacy.Body.Instructions.Any(i => i.Operand is MethodReference mr && mr.Name == "set_allowMSAA"))
        {
            using var coreAsm = ReadAssembly(corePath, managedDir);
            var camType = coreAsm.MainModule.GetType("UnityEngine.Camera");
            var setMsaaDef = camType?.Methods.FirstOrDefault(m => m.Name == "set_allowMSAA" && m.Parameters.Count == 1);
            if (setMsaaDef != null)
            {
                var setMsaaRef = asm.MainModule.ImportReference(setMsaaDef);
                var il = initLegacy.Body.GetILProcessor();
                var retIns = initLegacy.Body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
                il.InsertBefore(retIns, il.Create(OpCodes.Ldarg_0));
                il.InsertBefore(retIns, il.Create(OpCodes.Ldfld, camField));
                il.InsertBefore(retIns, il.Create(OpCodes.Ldc_I4_0));
                il.InsertBefore(retIns, il.Create(OpCodes.Callvirt, setMsaaRef));
                modified = true;
                Console.WriteLine("[CorpsePartyPatcher] Patched PostProcessLayer.InitLegacy() -> m_Camera.allowMSAA = false");
            }
        }

        var dithType = asm.MainModule.GetType("UnityEngine.Rendering.PostProcessing.Dithering");
        var dithRender = dithType?.Methods.FirstOrDefault(m => m.Name == "Render" && m.HasBody);
        if (dithRender != null)
        {
            int pinned = 0;
            foreach (var ins in dithRender.Body.Instructions)
            {
                if (ins.OpCode == OpCodes.Ldc_I4_1)
                {
                    ins.OpCode = OpCodes.Ldc_I4_0;
                    pinned++;
                    modified = true;
                }
            }
            if (pinned > 0)
                Console.WriteLine("[CorpsePartyPatcher] Pinned PostProcessing Dithering blue-noise index to 0");
        }

        if (modified)
            SaveAssembly(asm, dllPath);
    }
}
