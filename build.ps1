$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
New-Item -ItemType Directory -Force work,dist | Out-Null
$sha = 'D84BFFE9DECF1FA2B8755610407959F998209029C3B6B95A1B282CEB9983A36F'
if (!(Test-Path work/qr.zip)) {
    Invoke-WebRequest -UseBasicParsing 'https://api.nuget.org/v3-flatcontainer/qrcoder/1.6.0/qrcoder.1.6.0.nupkg' -OutFile work/qr.zip
}
if ((Get-FileHash work/qr.zip).Hash -ne $sha) { throw 'QRCoder checksum mismatch' }
Expand-Archive work/qr.zip work/qr -Force
npm.cmd ci --registry=https://registry.npmjs.org --ignore-scripts --no-audit --no-fund
if ($LASTEXITCODE) { throw 'npm ci failed' }
& '.\node_modules\@esbuild\win32-x64\esbuild.exe' box.js --bundle --minify --global-name=Box --outfile=work/box.min.js
if ($LASTEXITCODE) { throw 'esbuild failed' }
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$flags = @('/nologo','/codepage:65001','/optimize+','/r:work\qr\lib\net40\QRCoder.dll',
    '/resource:work\qr\lib\net40\QRCoder.dll,qr','/resource:mobile.html,phone','/resource:receive.html,receive',
    '/resource:work\box.min.js,box','/resource:licenses\Noble.txt,noble','/resource:licenses\QRCoder.txt,license')
& $csc /target:winexe /out:dist\SnapPaste.exe @flags App.cs Tabs.cs
if ($LASTEXITCODE) { throw 'App build failed' }
& $csc /out:work\test.exe /main:Test @flags App.cs Tabs.cs tests\Test.cs
if ($LASTEXITCODE) { throw 'Test build failed' }
& $csc /out:work\fixture.exe /main:Fixture @flags App.cs Tabs.cs tests\Fixture.cs
if ($LASTEXITCODE) { throw "Fixture build failed" }
Copy-Item LICENSE,EnableHotkey.cmd,README.md,README.en.md -Destination dist
New-Item -ItemType Directory -Force dist/licenses | Out-Null
Copy-Item licenses/*.txt dist/licenses
