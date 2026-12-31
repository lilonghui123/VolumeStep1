' VolumeStep1 watchdog: keep VolumeStep1.exe alive forever.
' Runs hidden under wscript.exe (Startup folder / HKCU Run / scheduled task).
Option Explicit
Dim sh, fso, svc, base, exe, logf, wlog, t0, c, running
Set sh = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
base = fso.GetParentFolderName(WScript.ScriptFullName)
exe = base & "\VolumeStep1.exe"
logf = base & "\vol.log"
wlog = base & "\watchdog.log"
If Not fso.FileExists(exe) Then WScript.Quit 1
Set svc = GetObject("winmgmts:\\.\root\cimv2")
c = 0
Do
  running = IsRunning()
  If running Then
    WScript.Sleep 5000
  Else
    t0 = Timer
    LogLine "start exe"
    sh.Run """" & exe & """ --log """ & logf & """", 0, True
    c = c + 1
    LogLine "exe exited after " & FormatNumber(Timer - t0, 1) & "s"
    ' exit right away looks like a startup failure: back off
    If Timer - t0 < 3 Then WScript.Sleep 5000 Else WScript.Sleep 2000
  End If
Loop

Function IsRunning()
  Dim list
  IsRunning = False
  On Error Resume Next
  Set list = svc.ExecQuery("SELECT ProcessId FROM Win32_Process WHERE Name='VolumeStep1.exe'")
  If Err.Number = 0 Then
    If list.Count > 0 Then IsRunning = True
  End If
  On Error GoTo 0
End Function

Sub LogLine(msg)
  On Error Resume Next
  Dim f
  Set f = fso.OpenTextFile(wlog, 8, True)
  f.WriteLine Now & "  " & msg
  f.Close
End Sub
