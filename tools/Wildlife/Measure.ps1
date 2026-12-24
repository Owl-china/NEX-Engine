# Run after building Beta. Tests only the benchmark map. Environment restored on exit.
param([ValidateRange(100,3600)][int]$Frames=361,[ValidateRange(0,12000)][int]$Animals=2000,
      [ValidateRange(1,30)][int]$Slots=1)
$ErrorActionPreference='Stop'
$engine=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$bin=Join-Path $engine 'Nex.Game\bin\Beta\net10.0'
$exe=Join-Path $bin 'Nex.exe'
if(!(Test-Path -LiteralPath $exe)){throw 'Build Nex.Game in Beta first.'}
$values=@{RA2_DIR=(Join-Path $engine 'assets\YR'); NEX_ASSETS=(Join-Path $engine 'assets\mesh\units'); NEX_ECO_STRESS='1'; NEX_ECO_TRACE='1'; NEX_STRESS='500'; NEX_FPS='360'; NEX_WILDLIFE="$Animals"; NEX_ECO_SLOTS="$Slots"}
$prior=@{}
$root=Join-Path $engine ('docs\performance\wildlife-'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Path $root | Out-Null
try {
    foreach($k in $values.Keys) {
        $prior[$k]=[Environment]::GetEnvironmentVariable($k)
        [Environment]::SetEnvironmentVariable($k,$values[$k])
    }
    $arguments="--shot ""$root\end.bmp"" $Frames 12 --mode perf --map 1 --weather clear"
    $proc=Start-Process -FilePath $exe -ArgumentList $arguments -WorkingDirectory $bin -WindowStyle Hidden -PassThru -Wait -RedirectStandardOutput "$root\run.log"
    if(!(Test-Path -LiteralPath "$root\end.bmp")){throw "Check run.log and crash.log"}
    'frame,frame_ms,update_ms,draw_ms,population,screen,visible,moving,fleeing,decisions,deferred,scares,blasts,texture_bytes,units,buildings,effects' | Set-Content "$root\frames.csv" -Encoding ascii
    Get-Content "$root\run.log" | Where-Object {$_ -like 'ECO,*'} | ForEach-Object {$_.Substring(4)} | Add-Content "$root\frames.csv" -Encoding ascii
    Write-Output $root
} finally {
    foreach($k in $prior.Keys){[Environment]::SetEnvironmentVariable($k,$prior[$k])}
}
