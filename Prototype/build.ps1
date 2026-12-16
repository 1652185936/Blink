param([switch]$Test)
$ErrorActionPreference = "Stop"
$root=Split-Path -Parent $PSScriptRoot
$compiler = Get-Command csc.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
$vswhere = Join-Path $([Environment]::GetFolderPath("ProgramFilesX86")) 'Microsoft Visual Studio\Installer\vswhere.exe'
if (Test-Path -LiteralPath $vswhere) {
    $installed = & $vswhere -latest -products '*' -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
    if ($installed) { $compiler = $installed }
}
if (!$compiler) { throw "Roslyn csc.exe not found" }
$ref = Join-Path $([Environment]::GetFolderPath("ProgramFilesX86")) 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
$libs = 'mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.IO.Compression','System.Xml','System.Runtime.Serialization','System.Xaml','WindowsBase','PresentationCore','PresentationFramework','System.Net.Http','System.Security'
$refs = $libs | ForEach-Object { "/reference:$ref\$_.dll" }
$code = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Select-Object -ExpandProperty FullName)
$dest = if($Test) { Join-Path $root '.impeccable\review' } else { Join-Path $root 'Preview' }
New-Item -Path $dest -ItemType Directory -Force | Out-Null
if($Test) {
    $code += @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Tests') -Filter '*.cs' -File | Select-Object -ExpandProperty FullName)
    $exe = Join-Path $dest 'Verify.exe'
    $flags = '/target:exe','/main:Blink.PreviewTest'
} else {
    $exe = Join-Path $dest 'Blink.exe'
    $flags = '/target:winexe','/main:Blink.Program'
}
& $compiler /nologo /noconfig /nostdlib+ /langversion:7.3 /codepage:65001 /optimize+ /utf8output @flags "/out:$exe" "/resource:$PSScriptRoot\Panel.xaml,Panel.xaml" "/resource:$PSScriptRoot\Details.xaml,Details.xaml" "/resource:$PSScriptRoot\Blink.ico,Blink.ico" "/resource:$PSScriptRoot\Zhazha-face.png,Zhazha-face.png" "/win32icon:$PSScriptRoot\Blink.ico" @refs @code
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
if($Test) {
    & $exe $dest
    if ($LASTEXITCODE -ne 0) { throw 'Preview checks failed' }
} else { Write-Output $exe }
