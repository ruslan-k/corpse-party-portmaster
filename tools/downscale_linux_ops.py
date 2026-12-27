#!/usr/bin/env python3
"""
Downscale Corpse Party's LinuxOP and LinuxOPEn VideoClips in-place inside
resources.assets + resources.resource to 960x540 4-slice VP8 WebM while
preserving BOTH Vorbis audio tracks (2010 and 2015 openings) and keeping
all 9,848 AudioClip byte offsets inside resources.resource untouched.
"""
import os
import pathlib
import subprocess
import sys
import tempfile
import UnityPy


def transcode_dual_vp8(raw: bytes, target_h: int = 540) -> tuple[bytes, int, int]:
    with tempfile.TemporaryDirectory() as td:
        inp = os.path.join(td, "in.webm")
        outp = os.path.join(td, "out.webm")
        with open(inp, "wb") as f:
            f.write(raw)
        # Preserve video (scaled to target_h, even width) + ALL audio tracks (0:a)
        cmd = [
            "ffmpeg", "-y", "-v", "error", "-i", inp,
            "-map", "0:v:0", "-map", "0:a",
            "-vf", f"scale=-2:{target_h}",
            "-c:v", "libvpx", "-b:v", "1800k", "-maxrate", "2400k", "-bufsize", "3600k",
            "-crf", "20", "-cpu-used", "4", "-slices", "4", "-threads", "4", "-auto-alt-ref", "0",
            "-c:a", "libvorbis", "-q:a", "4",
            "-f", "webm", outp,
        ]
        subprocess.run(cmd, check=True)
        data = pathlib.Path(outp).read_bytes()
        probe = subprocess.run(
            ["ffprobe", "-v", "error", "-select_streams", "v:0",
             "-show_entries", "stream=width,height", "-of", "csv=p=0", outp],
            capture_output=True, text=True, check=True
        ).stdout.strip()
        w, h = map(int, probe.split(","))
        return data, w, h


def main() -> int:
    if len(sys.argv) < 2:
        print("Usage: downscale_linux_ops.py <staged_data_dir> [target_height=540]")
        return 1
    staged = pathlib.Path(sys.argv[1])
    target_h = int(sys.argv[2]) if len(sys.argv) >= 3 else 540
    assets_p = staged / "resources.assets"
    res_p = staged / "resources.resource"
    if not assets_p.is_file() or not res_p.is_file():
        print("[downscale_linux_ops] Missing resources.assets or resources.resource", file=sys.stderr)
        return 1

    # Break any hardlink on resources.resource before writing in-place
    if res_p.stat().st_nlink > 1:
        tmp_copy = str(res_p) + ".copy"
        subprocess.run(["cp", "--reflink=auto", str(res_p), tmp_copy], check=True)
        os.replace(tmp_copy, res_p)

    env = UnityPy.load(str(assets_p))
    targets = {"LinuxOP", "LinuxOPEn"}
    changed = False

    with open(res_p, "r+b") as rf:
        for obj in env.objects:
            if obj.type.name != "VideoClip":
                continue
            tr = obj.read_typetree()
            name = tr.get("m_Name", "")
            if name not in targets:
                continue
            er = tr.get("m_ExternalResources", {})
            off = int(er.get("m_Offset", 0))
            sz = int(er.get("m_Size", 0))
            cur_h = int(tr.get("Height", tr.get("m_Height", 0)))
            if cur_h <= target_h:
                print(f"[downscale_linux_ops] {name}: already {cur_h}p, skipping")
                continue
            rf.seek(off)
            raw = rf.read(sz)
            new_bytes, nw, nh = transcode_dual_vp8(raw, target_h)
            if len(new_bytes) > sz:
                print(f"[downscale_linux_ops] WARNING: {name} re-encoded ({len(new_bytes)}) > orig ({sz}), skipping")
                continue
            rf.seek(off)
            rf.write(new_bytes)
            er["m_Size"] = len(new_bytes)
            for k in ("Width", "m_Width"):
                if k in tr:
                    tr[k] = nw
            for k in ("Height", "m_Height"):
                if k in tr:
                    tr[k] = nh
            obj.save_typetree(tr)
            changed = True
            print(f"[downscale_linux_ops] {name}: {cur_h}p ({sz/1048576:.1f} MiB) -> {nw}x{nh} VP8 ({len(new_bytes)/1048576:.1f} MiB)")

    if changed:
        tmp_a = str(assets_p) + ".tmp"
        with open(tmp_a, "wb") as f:
            f.write(env.file.save())
        os.replace(tmp_a, assets_p)

    return 0


if __name__ == "__main__":
    sys.exit(main())
