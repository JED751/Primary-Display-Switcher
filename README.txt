Toggle Primary Display for Windows 11

1. Extract the ZIP to a folder you plan to keep.
2. In Settings > System > Display, make sure both monitors are set to Extend.
3. Double-click TogglePrimaryDisplay.exe outside a game. Check which monitor
   is primary in Display settings, then double-click again to switch back.
4. In your keyboard software, set the button to Open File or Launch Program.
   Select the full path to the extracted TogglePrimaryDisplay.exe.

The program reads the active layout every time it runs. It requires exactly
two extended displays. Each press puts the other monitor at the Windows
desktop origin, which makes that monitor primary. It shifts both monitors
together so the relative layout stays the same.

Windows may still briefly animate or redraw the desktop. A running game may
stay on its existing monitor, depending on its display settings.

TogglePrimaryDisplay.cs is the source code. To rebuild it on a 64-bit Windows
PC, open PowerShell in the extracted folder and run this command:

& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /unsafe /out:TogglePrimaryDisplay.exe TogglePrimaryDisplay.cs

For a validation-only run in PowerShell:

Start-Process .\TogglePrimaryDisplay.exe -ArgumentList '--check' -Wait -PassThru | Select-Object ExitCode

Exit code 0 means Windows accepted the proposed layout. Exit code 1
means the utility displays an error message.
