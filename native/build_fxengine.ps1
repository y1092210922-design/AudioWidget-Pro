$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$vendor = Join-Path $root 'vendor\fxsound-app'
$distDir = Join-Path $root 'dist'
$objDir = Join-Path $PSScriptRoot 'build'
New-Item -ItemType Directory -Force -Path $distDir | Out-Null
New-Item -ItemType Directory -Force -Path $objDir | Out-Null

# 定位 VS Build Tools 的 vcvars64.bat
$vcvars = @(
    'E:\VSBuildTools\VC\Auxiliary\Build\vcvars64.bat',
    'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat',
    'C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat'
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $vcvars) {
    throw '未找到 vcvars64.bat，请确认 VS Build Tools 已安装到 E:\VSBuildTools'
}

Write-Host "使用编译环境: $vcvars"

$dspProj = Join-Path $vendor 'dsp\DfxDsp.vcxproj'
$apProj  = Join-Path $vendor 'audiopassthru\audiopassthru.vcxproj'
$dspLib  = Join-Path $vendor 'lib\Release-x64\DfxDsp.lib'
$apLib   = Join-Path $vendor 'lib\Release-x64\audiopassthru.lib'
$srcCpp  = Join-Path $PSScriptRoot 'FxEngine.cpp'
$outDll  = Join-Path $distDir 'FxEngine.dll'
$incDsp  = Join-Path $vendor 'dsp\include'
$incAp   = Join-Path $vendor 'audiopassthru\include'

$bat = Join-Path $objDir 'compile_fxengine.bat'
$batLines = @(
    '@echo off',
    "call `"$vcvars`" || exit /b 1",
    'echo === [1/3] Compiling DfxDsp.lib (x64 Release) ===',
    'msbuild "vendor\fxsound-app\dsp\DfxDsp.vcxproj" /p:Configuration=Release /p:Platform=x64 /p:PlatformToolset=v143 /m /nologo /v:minimal || exit /b 1',
    'echo === [2/3] Compiling audiopassthru.lib (x64 Release) ===',
    'msbuild "vendor\fxsound-app\audiopassthru\audiopassthru.vcxproj" /p:Configuration=Release /p:Platform=x64 /p:PlatformToolset=v143 /m /nologo /v:minimal || exit /b 1',
    'echo === [3/3] Linking FxEngine.dll (x64 static CRT) ===',
    'cl.exe /nologo /O2 /MT /EHsc /DUNICODE /D_UNICODE /I"vendor\fxsound-app\dsp\include" /I"vendor\fxsound-app\audiopassthru\include" /LD "native\FxEngine.cpp" "vendor\fxsound-app\lib\Release-x64\DfxDsp.lib" "vendor\fxsound-app\lib\Release-x64\audiopassthru.lib" /Fe:"dist\FxEngine.dll" /Fo:"native\build\\" /link /IMPLIB:"native\build\FxEngine.lib" ole32.lib uuid.lib winmm.lib advapi32.lib user32.lib shell32.lib crypt32.lib Wtsapi32.lib avrt.lib ksuser.lib setupapi.lib shlwapi.lib || exit /b 1',
    'echo === FxEngine.dll BUILD OK ==='
)
# 纯 ASCII 相对路径 + CRLF 换行，彻底免疫中文路径编码问题
[System.IO.File]::WriteAllText($bat, ($batLines -join "`r`n") + "`r`n", [System.Text.Encoding]::ASCII)

Push-Location $root
try {
    cmd.exe /c "native\build\compile_fxengine.bat"
    if ($LASTEXITCODE -ne 0) {
        throw "FxEngine.dll 编译失败，退出码 $LASTEXITCODE"
    }
} finally {
    Pop-Location
}

$fi = Get-Item $outDll
Write-Host ("编译成功: {0} ({1} KB)" -f $fi.FullName, [math]::Round($fi.Length / 1KB, 1))
