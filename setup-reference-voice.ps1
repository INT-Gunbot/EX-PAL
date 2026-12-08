param(
    [Parameter(Mandatory = $true)][string]$ReferenceAudio,
    [ValidateRange(0, 3600)][double]$StartSeconds = 0,
    [ValidateRange(3, 15)][int]$Seconds = 9
)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $ReferenceAudio).Path
$voice = Join-Path $env:LOCALAPPDATA 'EX-PAL\voice'
$runtime = Join-Path $voice 'runtime'
$venv = Join-Path $voice '.venv'
$python = Join-Path $venv 'Scripts\python.exe'
$revision = 'dc75ef90620157bc73cd2950614c79b4eba3ee01'
New-Item -ItemType Directory -Path $voice -Force | Out-Null

if (!(Test-Path -LiteralPath (Join-Path $runtime 'infer_onnx.py'))) {
    git init $runtime
    if ($LASTEXITCODE -ne 0) { throw '无法准备本地语音引擎目录。' }
    git -C $runtime fetch --depth 1 https://github.com/OpenMOSS/MOSS-TTS-Nano.git $revision
    if ($LASTEXITCODE -ne 0) { throw 'MOSS-TTS-Nano 下载失败。' }
    git -C $runtime checkout --detach $revision
    if ($LASTEXITCODE -ne 0) { throw '无法检出已验证的语音模型代码。' }
}
if ((git -C $runtime rev-parse HEAD) -ne $revision) { throw '已安装的语音引擎版本与本安装脚本不同。' }
if (!(Test-Path -LiteralPath $python)) {
    uv venv --python 3.12 $venv
    if ($LASTEXITCODE -ne 0) { throw '无法建立语音引擎 Python 环境。' }
}
uv pip install --python $python numpy==2.5.5 sentencepiece==0.2.3 onnxruntime==1.32.0 huggingface_hub==2.6.0 soundfile==0.14.0
if ($LASTEXITCODE -ne 0) { throw '无法安装语音引擎依赖。' }
uv pip install --python $python --index-url https://download.pytorch.org/whl/cpu torch==2.7.0 torchaudio==2.7.0
if ($LASTEXITCODE -ne 0) { throw '无法安装 CPU 版 PyTorch。' }

$candidate = Join-Path $voice ('reference-' + [guid]::NewGuid() + '.wav')
$line = '收到。我是帕尔，随时待命。'
$preview = Join-Path $voice 'voice-preview.wav'
$start = $StartSeconds.ToString([Globalization.CultureInfo]::InvariantCulture)
ffmpeg -v error -ss $start -i $source -t $Seconds -af 'volume=-3dB' -ar 48000 -c:a pcm_s16le $candidate
if ($LASTEXITCODE -ne 0) { throw '无法读取参考音频。' }
Push-Location $runtime
try {
    $env:HF_HUB_DISABLE_TELEMETRY = '1'
    & $python infer_onnx.py --text $line --prompt-audio-path $candidate --output-audio-path $preview --cpu-threads 4 --seed 42 --disable-wetext-processing
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $preview)) { throw '语音引擎自检未完成。' }
    Move-Item -LiteralPath $candidate -Destination (Join-Path $voice 'reference.wav') -Force
} finally {
    Pop-Location
    if (Test-Path -LiteralPath $candidate) { Remove-Item -LiteralPath $candidate }
}
Write-Output "参考音色已安装。试听文件位于 $preview"
