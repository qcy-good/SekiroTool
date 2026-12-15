#Requires AutoHotkey v2.0
#SingleInstance Force
SendMode("Input")
A_MenuMaskKey := "vkE8"        ; 防止 Alt 激活窗口菜单（vkE8 为未分配键）
ProcessSetPriority("High")     ; 高优先级，让底层键盘钩子及时吞键

; ============================================================
;  配置区（改完保存，右键托盘 Reload Script 生效）
; ============================================================
DODGE_HOLD := 30               ; 垫步时 LShift 短按的毫秒数（20~40）
BLOCK_GLOBAL_HOTKEYS := true   ; 【默认开启】只拦截 Alt+W/A/S/D 四个组合（防 Alt+D 弹豆包等）；Alt 本体始终透传，故 Alt+F4、Alt+Tab 等其他组合照常可用
SOLO_DETECT_MS := 40           ; 单独按 Alt 原地垫的判定窗口毫秒；先按住方向再按 Alt 为零延迟
; ============================================================

comboFired := false

; ===== 开关开启：Alt 本体透传，仅拦截 Alt+W/A/S/D 的尾键（豆包等全局热键不触发）=====
#HotIf WinActive("ahk_exe sekiro.exe") && BLOCK_GLOBAL_HOTKEYS
~*Alt::OnAlt
*!w::DodgeToward("w")
*!a::DodgeToward("a")
*!s::DodgeToward("s")
*!d::DodgeToward("d")
*Shift::OnSprint

; ===== 开关关闭：Alt 及组合全部透传（系统/其他软件都能收到）=====
#HotIf WinActive("ahk_exe sekiro.exe") && !BLOCK_GLOBAL_HOTKEYS
~*Alt::OnAlt
~*!w::DodgeToward("w")
~*!a::DodgeToward("a")
~*!s::DodgeToward("s")
~*!d::DodgeToward("d")
*Shift::OnSprint
#HotIf

; 任一方向键是否物理按下
AnyDirDown() {
    return GetKeyState("w","P") || GetKeyState("a","P")
        || GetKeyState("s","P") || GetKeyState("d","P")
}

; 纯 LShift 短按（原地垫，或方向已由物理键提供时）
PulseLShift() {
    global DODGE_HOLD
    try {
        Send("{LShift down}")
        Sleep(DODGE_HOLD)
    } finally {
        Send("{LShift up}")
    }
}

; Alt 主逻辑（Alt 本体透传，这里只负责决定垫步时机）
OnAlt(*) {
    global comboFired, SOLO_DETECT_MS
    comboFired := false

    ; 方向已按住（移动中闪避）→ 只补 LShift，零延迟定向
    if (AnyDirDown()) {
        PulseLShift()
        KeyWait("Alt")
        return
    }

    ; 方向还没按：在短窗口内等组合热键触发，超时则按原地垫处理
    waited := 0
    while (waited < SOLO_DETECT_MS && !comboFired) {
        Sleep(10)
        waited += 10
    }
    if (!comboFired)
        PulseLShift()
    KeyWait("Alt")
}

; Alt+方向组合回调：物理方向尾键被拦截，由脚本补发方向并短按 LShift
DodgeToward(dir) {
    global comboFired, DODGE_HOLD
    comboFired := true
    try {
        Send("{" dir " down}")
        Send("{LShift down}")
        Sleep(DODGE_HOLD)
        Send("{LShift up}")
        KeyWait(dir)
    } finally {
        Send("{LShift up}")
        Send("{" dir " up}")
    }
}

; 纯冲刺：按住期间压住 LShift；finally 保证一定抬起
OnSprint(*) {
    try {
        Send("{LShift down}")
        KeyWait("Shift")
    } finally {
        Send("{LShift up}")
    }
}

; 退出时保险：确保各键不卡在按下状态
OnExit(Cleanup)
Cleanup(*) {
    Send("{LShift up}")
    Send("{w up}")
    Send("{a up}")
    Send("{s up}")
    Send("{d up}")
}
