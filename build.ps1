param()
$ErrorActionPreference = 'Stop'

$frameworkName = if ([Environment]::Is64BitOperatingSystem) { 'Framework64' } else { 'Framework' }
$framework = Join-Path $env:WINDIR "Microsoft.NET\$frameworkName\v4.0.30319"
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'Windows .NET Framework 4.x C# compiler was not found.'
}

$assemblies = @(
    'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
    'System.Xml.dll', 'System.Xml.Linq.dll', 'System.IO.Compression.dll',
    'System.IO.Compression.FileSystem.dll', 'System.Xaml.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'WPF\WindowsBase.dll'
)
$references = $assemblies | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$sources = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File).FullName
$outputDir = New-Item -ItemType Directory -Force -Path (Join-Path $PSScriptRoot 'bin')
$exe = Join-Path $outputDir.FullName 'Xidu.exe'
$theme = Join-Path $PSScriptRoot 'src\Theme.xaml'
& $compiler /nologo /utf8output /target:winexe /platform:anycpu /optimize+ /codepage:65001 /main:LensReader.Program "/out:$exe" "/resource:$theme,LensReader.Theme.xaml" $references $sources
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)." }
Write-Output $exe
