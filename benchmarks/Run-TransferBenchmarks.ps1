[CmdletBinding()]
param(
 [string]$SourceRoot=(Join-Path $env:RUNNER_TEMP 'FileLabs-Bench-Source'),
 [string]$DestinationRoot=(Join-Path $env:RUNNER_TEMP 'FileLabs-Bench-Destination'),
 [string]$OutputDirectory=(Join-Path $PWD 'benchmark-results'),
 [int]$SmallFileCount=2000,[int]$LargeFileMiB=256,[int]$MixedFileCount=200,
 [int]$Repeats=2,[int[]]$Concurrency=@(1,2,4,8),[switch]$KeepTestData
)
$ErrorActionPreference='Stop'
New-Item -ItemType Directory -Force -Path $SourceRoot,$DestinationRoot,$OutputDirectory | Out-Null
$runId=Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$SourceRoot=Join-Path $SourceRoot "FileLabs-Benchmark-$runId-Source"
$DestinationRoot=Join-Path $DestinationRoot "FileLabs-Benchmark-$runId-Destination"
New-Item -ItemType Directory -Force -Path $SourceRoot,$DestinationRoot | Out-Null
$native=@'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
public static class FileLabsBenchNative {
 private delegate uint Progress(long a,long b,long c,long d,uint e,uint f,IntPtr g,IntPtr h,IntPtr i);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,EntryPoint="CopyFileExW")]
 private static extern bool CopyFileEx(string s,string d,Progress p,IntPtr x,IntPtr c,uint flags);
 public static void CopyMany(string[] sources,string destination,int workers) {
  System.Threading.Tasks.Parallel.ForEach(System.Linq.Enumerable.Range(0,sources.Length),
   new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=workers}, i => {
    string s=sources[i], d=System.IO.Path.Combine(destination,System.IO.Path.GetFileName(s));
    Progress cb=(a,b,c,e,f,g,h,j,k)=>0;
    uint flags=1u | (new System.IO.FileInfo(s).Length >= 64L*1024*1024 ? 0x1000u : 0u);
    if(!CopyFileEx(s,d,cb,IntPtr.Zero,IntPtr.Zero,flags)) throw new Win32Exception(Marshal.GetLastWin32Error());
    GC.KeepAlive(cb);
   });
 }
}
'@
Add-Type -TypeDefinition $native
function New-TestFile([string]$Path,[long]$Bytes,[byte[]]$Buffer) {
 $fs=[IO.File]::Open($Path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
 try { $left=$Bytes; while($left -gt 0) { $n=[int][Math]::Min($Buffer.Length,$left); $fs.Write($Buffer,0,$n); $left-=$n }; $fs.Flush($true) } finally { $fs.Dispose() }
}
function Reset-Directory([string]$Path) {
 if(Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Recurse -Force }
 New-Item -ItemType Directory -Force -Path $Path | Out-Null
}
function Invoke-Profile([string]$Name,[IO.FileInfo[]]$Files,[int]$Workers,[int]$Repeat) {
 $dest=Join-Path $DestinationRoot "$Name-w$Workers-r$Repeat"; Reset-Directory $dest
 $opts=[Threading.Tasks.ParallelOptions]::new(); $opts.MaxDegreeOfParallelism=$Workers
 $sw=[Diagnostics.Stopwatch]::StartNew()
 [FileLabsBenchNative]::CopyMany([string[]]@($Files | ForEach-Object { $_.FullName }),$dest,$Workers)
 $sw.Stop()
 $copied=@(Get-ChildItem -LiteralPath $dest -File)
 if($copied.Count -ne $Files.Count) { throw "File count validation failed for $Name / $Workers workers" }
 foreach($f in $Files) { if((Get-Item -LiteralPath (Join-Path $dest $f.Name)).Length -ne $f.Length) { throw "Length mismatch: $($f.Name)" } }
 $total=$Files | Measure-Object -Property Length -Sum
 [pscustomobject]@{Profile=$Name;Workers=$Workers;Repeat=$Repeat;Files=$Files.Count;Bytes=[long]$total.Sum;Seconds=[Math]::Round($sw.Elapsed.TotalSeconds,3);MiBPerSecond=[Math]::Round(($total.Sum/1MB)/$sw.Elapsed.TotalSeconds,2);FilesPerSecond=[Math]::Round($Files.Count/$sw.Elapsed.TotalSeconds,1);Validation='File count and lengths passed';CopyMethod='CopyFileExW';UnbufferedThresholdMiB=64}
}
Write-Host 'Creating deterministic test datasets...'
$buf=New-Object byte[] (1MB); $rng=[Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($buf)
$profiles=@{}
$small=Join-Path $SourceRoot 'small'; Reset-Directory $small
for($i=0;$i -lt $SmallFileCount;$i++){ New-TestFile (Join-Path $small ('small-{0:D5}.bin' -f $i)) 32768 $buf }
$profiles['Small files']=@(Get-ChildItem $small -File)
$large=Join-Path $SourceRoot 'large'; Reset-Directory $large
New-TestFile (Join-Path $large 'large-file.bin') ([long]$LargeFileMiB*1MB) $buf
$profiles['Large file']=@(Get-ChildItem $large -File)
$mixed=Join-Path $SourceRoot 'mixed'; Reset-Directory $mixed
for($i=0;$i -lt $MixedFileCount;$i++){ $size=if(($i%10)-eq 0){4MB}else{256KB}; New-TestFile (Join-Path $mixed ('mixed-{0:D5}.bin' -f $i)) $size $buf }
$profiles['Mixed files']=@(Get-ChildItem $mixed -File); $rng.Dispose()
$cpu=(Get-CimInstance Win32_Processor | Select-Object -First 1 -ExpandProperty Name)
$os=Get-CimInstance Win32_OperatingSystem
$rows=[Collections.Generic.List[object]]::new()
foreach($p in $profiles.GetEnumerator()){ foreach($w in $Concurrency){ for($r=1;$r -le $Repeats;$r++){ Write-Host "$($p.Key): $w workers, repeat $r/$Repeats"; $rows.Add((Invoke-Profile $p.Key $p.Value $w $r)) } } }
$stamp=Get-Date -Format 'yyyyMMdd-HHmmss'; $csv=Join-Path $OutputDirectory "FileLabs-Benchmark-$stamp.csv"; $json=Join-Path $OutputDirectory "FileLabs-Benchmark-$stamp.json"
$rows | Export-Csv -NoTypeInformation -Encoding utf8 -Path $csv
$summary=[ordered]@{GeneratedUtc=[DateTime]::UtcNow.ToString('o');Machine=$env:COMPUTERNAME;Processor=$cpu;LogicalProcessors=[Environment]::ProcessorCount;MemoryGiB=[Math]::Round($os.TotalVisibleMemorySize/1MB,1);OS=$os.Caption;SourceRoot=$SourceRoot;DestinationRoot=$DestinationRoot;Note='Hosted runner storage is virtualised. Results are not physical HDD or independent NAS measurements. CopyFileExW; validation checks file count and lengths, not full hashes.';Results=@($rows)}
$summary | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 $json
$rows | Format-Table Profile,Workers,Repeat,Files,MiBPerSecond,FilesPerSecond,Seconds -AutoSize
if(-not $KeepTestData) {
 Remove-Item -LiteralPath $SourceRoot,$DestinationRoot -Recurse -Force -ErrorAction SilentlyContinue
}
