$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
 $fx="$env:windir/Microsoft.NET/Framework64/v4.0.30319"
 $win="$env:windir/System32/WinMetadata"
 $runtime=Get-ChildItem "$env:windir/Microsoft.NET/assembly/GAC_MSIL/System.Runtime" -Filter System.Runtime.dll -Recurse | Select-Object -First 1
 $refs=@("/r:$win/Windows.Media.winmd","/r:$win/Windows.Foundation.winmd","/r:$win/Windows.Storage.winmd","/r:$fx/System.Runtime.WindowsRuntime.dll","/r:$($runtime.FullName)","/r:System.Web.Extensions.dll")
 & "$fx/csc.exe" /nologo /target:exe /platform:x64 /optimize /out:Deck.exe @refs Deck.cs PlayerControls.cs
 if($LASTEXITCODE){throw 'Deck build failed'}
 & ./Deck.exe --assets assets
 if($LASTEXITCODE){throw 'Asset generation failed'}
} finally {Pop-Location}
