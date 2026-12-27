# Corpse Party (2021) — Native ARM64 PortMaster Port

Native 64-bit ARM (`aarch64`) Linux PortMaster port of **Corpse Party (2021)** (Team GrisGris / MAGES. / XSEED Games, GOG Windows build `v2021-10-20 (64bit) (50882)`, Unity `2020.3.14f1` Mono) built on top of [`wild1walker/portmaster-unity`](https://github.com/wild1walker/portmaster-unity).

Targeted and QA-verified on **three** handheld profiles:
- **Anbernic RG Vita PRO** (RK3576, Mali-G52 MC3, 1920×1080 60 Hz OLED, 4 GB RAM, ROCKNIX Wayland/Sway)
- **TrimUI Smart Pro S** (Allwinner A523, Mali-G57 MC1, 1280×720 60 Hz KMSDRM, 1 GB RAM + ZRAM, spruceOS 4.7.0)
- **R36S** (RK3326, Mali-G31 MP2, 640×480 4:3 letterboxed to 640×360 16:9, 1 GB RAM, Arch-R)

> **No game assets or proprietary engine binaries are included in this repository.**
> You must supply your own legitimately purchased GOG Windows copy of **Corpse Party (2021)**. The build script fetches the official Unity `2020.3.14f1` Android ARM64 player directly from Unity's servers and converts all textures, shaders, videos, and audio bundles locally from your copy.

---

## Highlights & Technical Notes

- **Native ARM64 Unity 2020.3.14f1 Mono Execution:** Runs natively on `aarch64` via `ua_host` + `libil2cpp_mono.so` + ARM64 `unity-2020.3-mbe` (`libmonobdwgc-2.0.so` with Boehm GC thread-exit crash guard) and the official Unity `2020.3.14f1` Android ARM64 player (zero Box64/Wine overhead).
- **100% Native Unity Audio + ~287 MiB RAM Streaming Optimization (`tools/rechunk_audio_bundles.py`):**
  - Corpse Party (2021) uses native Unity `AudioClip`s (9,848 voice/audio clips in `resources.resource` + loose `StreamingAssets/PC/` AssetBundles) with zero external audio middleware.
  - Re-chunks all 15 non-chunked LZMA/LZ4HC audio & manifest bundles into 128 KiB chunked LZ4 (`flags=0xc2`, `BuildTarget.Android`), eliminating Unity 2020.3 Android's `Failed to decompress data for the AssetBundle` error.
  - Switches all **87 BGM tracks** (`BGM/bgmdata`, `223.6 MiB`) and **1,328 voice clips** (`Voice2/voice2data`, `64.1 MiB`) from `CompressedInMemory` (`m_LoadType = 1`) to **`Streaming` (`m_LoadType = 2`, uncompressed `flags=0xc0`)**. Because Vorbis audio is already compressed, disk size is unchanged while runtime RSS drops by **~224–287 MiB** (bringing RG Vita PRO to `263–295 MB` RSS and cutting R36S zRAM swap from `397 MB` down to `13 MB` with 2.5× faster boot).
- **Mali ASTC Textures & GLES 3.00 Shaders (`tools/convert.json`, `tools/audit_gles3_assets.py`):**
  - Compresses **2,692 textures** (`BC7`, `CrunchedDXT5`, `RGBA32/RGB24` up to `3072×3072`) to `1.0×` Mali ASTC 6×6 (and `4×4` for SDF fonts, UI, portraits, buttons, and icons), cutting uncompressed VRAM from **`19,997 MB → 2,788 MB` (`7.2×`)** with crisp text readability even on 640×480.
  - Translates all 9 Direct3D 11-only shaders in `StreamingAssets/PC/Event/eventdata*` (`AS_Custom/Sprite_normal_effect_v2` + particles) to GLES 3.00 (`highp`); **24/24 shaders pass `malioc:Mali-G52` and `malioc:Mali-G31` with 0 errors**, 0 heavy/spilling shaders, and `fillrate_bottleneck_1080p_risk: false`.
- **Dual-Track VP8 Opening Movies (`tools/downscale_linux_ops.py`):**
  - Transcodes the built-in `LinuxOP` and `LinuxOPEn` `VideoClip`s in-place inside `resources.assets` + `resources.resource` to `960×540` / `952×540` 4-slice VP8 WebM (`35.7 → 16.9 MiB` and `35.5 → 16.7 MiB`), preserving **both** 2010 and 2015 Vorbis audio tracks and leaving all 9,848 AudioClip stream offsets intact. Omits unused 115 MiB Windows H.264 `StreamingAssets/Movie/*.mp4`.
- **Single-Pass Managed & InputManager Patching (`tools/CorpsePartyPatcher`, `tools/patch_ggm.py`):**
  - Redirects `BackUpDataFunction.PC_Path` from Windows `AppData\CorpseParty\` to `Application.persistentDataPath + "/SaveData/"` (`corpseparty/data/external/SaveData/`, 0 `$HOME` leaks).
  - Switches `MovieCTRL.Other_Start()` to the built-in VP8 `movie_linux` / `movie_linux_en` clips.
  - Stubs desktop-only `GalaxyManager` (keeping `Awake()` for non-null `Instance`) and `SteamManager` (`Initialized => false`), and locks `Screen.SetResolution()` to `ua_host`/`UA_RENDER_SIZE`.
  - Remaps all `PC_XBOX_1P_*` legacy `InputManager` entries to Android `ua_host` axes/buttons (`PC_XBOX_1P_LKey_Vertical: invert=False` to match `PadInputCTRL.Get_Button2`'s internal `16↔29 / 17↔28` inversion on Android `AXIS_HAT_Y`), stubs `PadInputCTRL.Call_KeyboardUpdate()` against gamepad-to-keyboard synthesis, and fixes separate Android `LT`/`RT` trigger axes in `Call_JoystickUpdate()`.
  - Enables mobile 4-tap `BloomRenderer.fastMode`, disables `m_Camera.allowMSAA`, pins PPv2 `Dithering` index `0`, and disables `Log`/`Warning` stack-trace unwinding.
- **Adaptive Launcher (`portmaster/Corpse Party.sh`, `portmaster/corpseparty/port.env`):**
  - Automatically selects `UA_ASPECT=16:9` + `UA_RENDER_SIZE=640x360` on `<= 800 px` 4:3 panels (R36S) and native `UA_RENDER_SIZE=1280x720` on 16:9 handhelds (TrimUI Smart Pro S native 720p KMSDRM; RG Vita PRO GPU-scaled to 1080p Wayland + RK3576 A72 thread affinity).
  - Supports spruceOS PortMaster lookup (`/mnt/SDCARD/Persistent/portmaster/PortMaster`) and includes a surgical spruceOS ALSA speaker guard (`AUDIODEV=plughw:0,0` when `~/.asoundrc` points `spruce_speaker` to an undefined `Playback` alias, without touching Bluetooth `spruce_bt` or USB `spruce_usb`).
  - Guards against empty stub `/tmp/gamecontrollerdb.txt` files on Arch-R by falling back to `$controlfolder/gamecontrollerdb.txt`.

---

## Verified QA Metrics (`portmaster-bench`)

| Metric | Anbernic RG Vita PRO (`rgvitapro-rocknix`) | TrimUI Smart Pro S (`tsps-spruce`, 1:1 calibrated) | R36S (`r36s-archr`) |
|---|---|---|---|
| Display / Render Resolution | `1280×720` → `1920×1080` (`viewport_warning: null`) | Native `1280×720` KMSDRM (`[0,0,1280,720]`, `viewport_warning: null`) | `640×360` (16:9) → `640×480` (`[0,60,640,420]`, `viewport_warning: null`) |
| Static Lint (`pm_lint_port`) | `ok: true`, **0 errors** (6 ARM64 ELFs, `glibc ≤ 2.30`) | `ok: true`, **0 errors** (6 ARM64 ELFs, `glibc ≤ 2.30 ≤ 2.38`) | `ok: true`, **0 errors** (6 ARM64 ELFs, `glibc ≤ 2.30`) |
| Shader Validation (`malioc`) | Mali-G52: **24/24 OK, 0 errors**, 0 heavy/spilling | GLES 3.00 / Mali-G57: **0 shader errors**, 0 heavy/spilling | Mali-G31: **24/24 OK, 0 errors**, 0 heavy/spilling |
| Gameplay FPS (`fps_hud` / `UA_FPS`) | **66.9 avg** (52.4 p1_low / 71.5 max; session 68.9 avg) | **59.8 avg** (`59.8–60.2` classroom/hallway, `p50 16.4–16.8 ms`, 0 hitches; session 56.8 avg) | **24.5 avg** (17.9 min / 30.4 max; menu peak 43.0) |
| Audio (BGM + SE + JP Voice + OP) | ALSA `RUNNING`, `-21` to `-39 dBFS`, **0 dropouts** | ALSA `RUNNING` 48 kHz, `-25` to `-39 dBFS`, **0 dropouts** (steady play & teardown) | ALSA `RUNNING`, `-21` to `-38 dBFS`, **0 dropouts** |
| Memory Footprint (`ua_host` RSS) | **`263–295 MB`** (`~2.5 GB` free, `0 MB` swap) | **`263–274 MB`** (`222–225 MB` free, `8 MB` zRAM, `0` OOM kills, PSI `0.00`) | **`169–267 MB`** (`240–269 MB` free, `0` OOM kills) |
| Saves & Relaunch Persistence | `CPSYSTEM.bin`, `RepeatedFear.ini`, `CPTEMP1.bin` (`657 KB`) verified via `Resume` after relaunch; **0 `$HOME` leaks**, `hotkey_exit_ok: true` | `CPSYSTEM.bin`, `RepeatedFear.ini`, `CPTEMP1.bin` (`657 KB`) verified via `Resume` after relaunch; **0 `$HOME` leaks**, `hotkey_exit_ok: true` | `CPSYSTEM.bin`, `RepeatedFear.ini`, `CPTEMP1.bin` (`657 KB`) verified via `Resume` after relaunch; **0 `$HOME` leaks**, `pre_relaunch_hotkey_exit_ok: true` |
| Packaged Port Footprint | **`2.1 GB`** (`1.53 GB` APK + `530 MB` loose `StreamingAssets/` + `30 MB` ARM64 runtime) | Same universal package (`2.1 GB`) | Same universal package (`2.1 GB`) |

---

## Requirements (Build Machine)

- Linux x86_64 or arm64 host with ~10 GB temporary free disk space
- `git`, `curl`, `zip`, `tar`, `ffmpeg`/`ffprobe` (with `libvpx` + `libvorbis`), `innoextract` (if starting from GOG `.exe`), Rust/Cargo (to build `pmu`), `.NET 8 SDK` (`dotnet`), and Python 3 with `UnityPy` and `lz4` (`pip install UnityPy lz4`)
- GOG Windows copy of **Corpse Party (2021)** (installer `.exe` or unpacked directory containing `CorpseParty_Data/`)
- Optionally, the prebuilt open-source ARM64 runtime zip (`CorpseParty-ARM64-Runtime-v1.0.0.zip`) from the [GitHub Releases](https://github.com/ruslan-k/corpse-party-portmaster/releases) page to skip cross-compiling `ua_host` and Mono `unity-2020.3-mbe`

---

## Building the Port

1. Clone this repository and (optionally) extract the open-source ARM64 runtime release archive:

   ```bash
   git clone https://github.com/ruslan-k/corpse-party-portmaster.git
   cd corpse-party-portmaster
   mkdir -p prebuilt
   unzip CorpseParty-ARM64-Runtime-v1.0.0.zip -d prebuilt
   ```

2. Run `build.sh` pointing to your GOG Windows **Corpse Party (2021)** directory or installer `.exe`:

   ```bash
   ./build.sh --game "/path/to/Corpse Party (2021)"
   ```

   (`build.sh` automatically clones `portmaster-unity`, converts DX11 shaders and 2,692 textures to ASTC, downscales `LinuxOP`/`LinuxOPEn` to dual-track 540p VP8, patches `globalgamemanagers` + Managed DLLs, fetches Unity `2020.3.14f1` Android player, packs `corpseparty.apk` + loose `StreamingAssets`, and re-chunks/streams the audio AssetBundles into `out/portmaster/`.)

3. Copy `out/portmaster/Corpse Party.sh` and `out/portmaster/corpseparty/` into your handheld's `ports/` folder (e.g. `/storage/roms/ports/` on ROCKNIX / Arch-R, or `/mnt/SDCARD/Roms/ports/` on TrimUI Smart Pro S spruceOS).

---

## Controls

| Action | Xbox Layout (RG Vita PRO) | Nintendo Layout (R36S / TrimUI Smart Pro S) |
|---|---|---|
| Move / Menu Navigation | D-Pad / Left Stick | D-Pad / Left Stick |
| Confirm / Check / Next Dialogue | `A` (South) | `B` (South) |
| Cancel / Run (hold) | `B` (East) | `A` (East) |
| In-Game Menu (`Temp Save / Inventory / Backlog / Config`) | `Y` (North) | `X` (North) |
| Skip Read Dialogue | `X` (West) | `Y` (West) |
| Show / Hide Dialogue Window | `LB` (`L1`) | `L1` |
| Return to Title Prompt | `Start` | `Start` |
| Exit Port (`gptokeyb2`) | `Select + Start` | `Select + Start` |

---

## Runtime Configuration (`corpseparty/port.env`)

- **Auto Resolution & Aspect:** Detects `$DISPLAY_WIDTH`: on `<= 800 px` panels (R36S `640×480`), sets `UA_ASPECT=16:9` and `UA_RENDER_SIZE=640x360`; on larger 16:9 panels (TrimUI Smart Pro S native `1280×720` KMSDRM, RG Vita PRO `1920×1080` Wayland), sets `UA_RENDER_SIZE=1280x720`.
- `UA_FRAME_RATE=desktop` — Respects the game's VSync / 60 FPS pacing cleanly.
- `UA_PRESENT_THREAD=1`, `UA_GL_ARENA_MB=16`, `UA_GL_MEMO=0` — Dedicated presentation thread (Wayland & KMSDRM) and 16 MB GLES3 vertex arena.
- `UA_IDLE_FPS=20:60` — Drops to 20 FPS after 60 s idle and wakes on the first input frame.
- `UA_AFFINITY` — On 8-core big.LITTLE SoCs (RK3576 `4×A53` + `4×A72`; Allwinner A523 8-core mode `4×1.4 GHz` + `4×2.0 GHz`), pins hot Unity, job, Mali, present, and video decoder threads to cores `4-7`.
- `UA_MONO64_ASSEMBLIES=scripting` — Loads only `ScriptingAssemblies.json` at startup.
- `UA_FPS=0` — Set to `1` or `5` to log FPS and frame-time telemetry in `corpseparty/log.txt`.

---

## License & Credits

- Port scripts, `CorpsePartyPatcher`, `downscale_linux_ops.py`, `patch_ggm.py`, `rechunk_audio_bundles.py`, and `audit_gles3_assets.py` are licensed under the **MIT License** (see [LICENSE](LICENSE)).
- Built on [`wild1walker/portmaster-unity`](https://github.com/wild1walker/portmaster-unity).
- **Corpse Party (2021)** is © Team GrisGris / MAGES. / XSEED Games / Marvelous. All game assets remain the property of their respective owners.
