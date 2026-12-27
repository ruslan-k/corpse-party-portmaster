#!/usr/bin/env python3
"""
Fix and optimize Corpse Party (2021) StreamingAssets/PC audio & manifest AssetBundles
for ARM64 Android/Linux ua_host (RG Vita PRO + R36S 1 GB RAM):

1. Large streaming audio banks (BGM/bgmdata ~224 MiB, Voice2/voice2data ~64 MiB):
   Switch all AudioClips from CompressedInMemory (m_LoadType=1) to Streaming
   (m_LoadType=2) and save as uncompressed UnityFS (packer="none", flags=0xc0)
   with BuildTarget.Android (13). Vorbis audio is already compressed so file size
   is unchanged (~0.7 MiB diff), while runtime RAM drops by ~287 MiB (eliminating
   zRAM thrashing on R36S 1 GB and cutting boot time 3x).
2. All other non-chunked audio/manifest bundles (SE/sedata, SYSSE/syssedata,
   VOICE/voicedata, and folder manifests):
   Re-chunk into 128 KiB LZ4 blocks (packer="lz4", flags=0xc2, BuildTarget.Android)
   so Unity 2020.3 Android never hits 'Failed to decompress data for the AssetBundle'.
"""
import os
import struct
import sys
import UnityPy
from UnityPy.enums import BuildTarget

STREAMING_BUNDLES = {"BGM/bgmdata", "Voice2/voice2data"}


def bundle_flags(path: str):
    with open(path, "rb") as fh:
        data = fh.read(262144)
    if not data.startswith(b"UnityFS\x00"):
        return None
    pos = data.index(0, 0) + 1 + 4
    pos = data.index(0, pos) + 1
    pos = data.index(0, pos) + 1
    _size, _csz, _dsz, flags = struct.unpack(">QIII", data[pos:pos + 20])
    return flags


def main() -> int:
    if len(sys.argv) != 2:
        print(f"Usage: {sys.argv[0]} <out_streaming_pc_dir>")
        return 2

    out_root = sys.argv[1]
    count = 0

    for dirpath, _, files in sorted(os.walk(out_root)):
        for fname in sorted(files):
            if fname.endswith(".manifest"):
                continue
            out_path = os.path.join(dirpath, fname)
            rel = os.path.relpath(out_path, out_root)
            flags = bundle_flags(out_path)
            if flags is None:
                continue

            is_stream = rel in STREAMING_BUNDLES
            if is_stream:
                orig_sz = os.path.getsize(out_path)
                env = UnityPy.load(out_path)
                bf = list(env.files.values())[0]
                clips_changed = 0
                for name, sf in bf.files.items():
                    if hasattr(sf, "target_platform"):
                        sf.target_platform = BuildTarget.Android
                        for obj in sf.objects.values():
                            if obj.type.name == "AudioClip":
                                t = obj.read_typetree()
                                if t.get("m_LoadType") != 2:
                                    t["m_LoadType"] = 2  # Streaming
                                    obj.save_typetree(t)
                                    clips_changed += 1
                        if clips_changed > 0 and hasattr(sf, "mark_changed"):
                            sf.mark_changed()
                if clips_changed == 0 and flags == 0xc0:
                    continue
                repacked = bf.save(packer="none")
                tmp_path = out_path + ".tmp"
                with open(tmp_path, "wb") as fh:
                    fh.write(repacked)
                os.replace(tmp_path, out_path)
                count += 1
                print(
                    f"[stream ] {rel:20s}: {orig_sz / 1048576:6.2f} -> "
                    f"{len(repacked) / 1048576:6.2f} MiB ({clips_changed} clips -> Streaming, flags=0xc0, Android)",
                    flush=True,
                )
            elif flags != 0xc2:
                orig_sz = os.path.getsize(out_path)
                env = UnityPy.load(out_path)
                bf = list(env.files.values())[0]
                for name, sf in bf.files.items():
                    if hasattr(sf, "target_platform") and sf.target_platform != BuildTarget.Android:
                        sf.target_platform = BuildTarget.Android
                        if hasattr(sf, "mark_changed"):
                            sf.mark_changed()
                repacked = bf.save(packer="lz4")
                tmp_path = out_path + ".tmp"
                with open(tmp_path, "wb") as fh:
                    fh.write(repacked)
                os.replace(tmp_path, out_path)
                count += 1
                print(
                    f"[rechunk] {rel:20s}: {orig_sz / 1048576:6.2f} -> "
                    f"{len(repacked) / 1048576:6.2f} MiB (flags=0xc2, Android)",
                    flush=True,
                )

    print(f"Done: updated {count} AssetBundle(s).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
