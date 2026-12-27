#!/usr/bin/env python3
"""
Patch Corpse Party (2021) globalgamemanagers for ARM64 Android/Linux ua_host:
1. Remap InputManager PC_XBOX_1P_* axes & Start/Select buttons to Unity Android ua_host layout:
   - Left Stick:  axis 0 (X), axis 1 (Y, invert=True)
   - Right Stick: axis 2 (Z), axis 3 (RZ, invert=True)
   - D-Pad:       axis 4 (HAT_X), axis 5 (HAT_Y, invert=True)
   - Triggers:    axis 6 (LTRIGGER), axis 7 (RTRIGGER)
   - Select:      PC_XBOX_1P_Button6 -> joystick 1 button 11
   - Start:       PC_XBOX_1P_Button7 -> joystick 1 button 10
2. Ensure PlayerSettings.defaultIsNativeResolution = True.
3. Disable Mono Log/Warning stack-trace unwinding (keep Error/Assert/Exception).
"""
import os
import sys
import UnityPy


AXIS_MAP = {
    "PC_XBOX_1P_LStick_Horizontal": (0, False),
    "PC_XBOX_1P_LStick_Vertical":   (1, True),
    "PC_XBOX_1P_RStick_Horizontal": (2, False),
    "PC_XBOX_1P_RStick_Vertical":   (3, True),
    "PC_XBOX_1P_LKey_Horizontal":   (4, False),
    "PC_XBOX_1P_LKey_Vertical":     (5, False),  # Android AXIS_HAT_Y (-1=UP,+1=DOWN) matches PadInputCTRL Get_Button2(16->29,17->28)
    "PC_XBOX_1P_Trigger_L":         (6, False),
    "PC_XBOX_1P_Trigger_R":         (7, False),
}

BTN_MAP = {
    "PC_XBOX_1P_Button6": "joystick 1 button 11",  # Android SELECT
    "PC_XBOX_1P_Button7": "joystick 1 button 10",  # Android START
}


def main() -> int:
    if len(sys.argv) < 2:
        print("Usage: patch_ggm.py <staged_data/globalgamemanagers>")
        return 1
    path = sys.argv[1]
    env = UnityPy.load(path)
    changed = False

    for obj in env.objects:
        if obj.type.name == "InputManager":
            tr = obj.read_typetree()
            mod = 0
            for a in tr.get("m_Axes", []):
                name = a.get("m_Name", "")
                if name in AXIS_MAP:
                    axis, inv = AXIS_MAP[name]
                    if a.get("axis") != axis or a.get("invert") != inv:
                        a["axis"] = axis
                        a["invert"] = inv
                        mod += 1
                elif name in BTN_MAP:
                    btn = BTN_MAP[name]
                    if a.get("positiveButton") != btn:
                        a["positiveButton"] = btn
                        mod += 1
            if mod:
                obj.save_typetree(tr)
                changed = True
                print(f"[patch_ggm] Remapped {mod} PC_XBOX_1P_* InputManager entries for Android/ua_host")

        elif obj.type.name == "PlayerSettings":
            tr = obj.read_typetree()
            mod = False
            if tr.get("defaultIsNativeResolution") is False:
                tr["defaultIsNativeResolution"] = True
                mod = True
            st = tr.get("m_StackTraceTypes")
            if isinstance(st, list) and len(st) >= 5 and (st[2] != 0 or st[3] != 0):
                st = list(st)
                st[2] = 0
                st[3] = 0
                tr["m_StackTraceTypes"] = st
                mod = True
            if mod:
                obj.save_typetree(tr)
                changed = True
                print("[patch_ggm] Updated PlayerSettings (defaultIsNativeResolution=True, Log/Warning stack traces off)")

    if changed:
        tmp = path + ".tmp"
        with open(tmp, "wb") as f:
            f.write(env.file.save())
        os.replace(tmp, path)
    return 0


if __name__ == "__main__":
    sys.exit(main())
