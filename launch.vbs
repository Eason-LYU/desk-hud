' 静默启动 Desk HUD。
' 用 WScript.Shell.Run 走 CreateProcess，不经过 Explorer 的 ShellExecute，
' 可以避开未签名 exe 的「打开文件 - 安全警告」提示。
Dim fso, sh, dir
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
sh.Run """" & dir & "\DeskHud.exe""", 0, False
