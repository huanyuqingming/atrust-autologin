$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$uiaCore = "C:\Windows\System32\UIAutomationCore.dll"
$interopDll = Join-Path $scriptDir "Interop.UIAutomationClient.dll"

if (-not (Test-Path $csc)) {
    throw "未找到 .NET Framework 4.x 编译器: $csc"
}
if (-not (Test-Path $uiaCore)) {
    throw "未找到 Windows UIAutomationCore.dll: $uiaCore"
}

# Step 1: Generate native COM UIA3 interop assembly from Windows UIAutomationCore.dll
if (-not (Test-Path $interopDll)) {
    Write-Host "正在生成原生 UIA3 互操作组件 Interop.UIAutomationClient.dll ..."
    $tlbCode = @'
using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

public class Uia3TlbGen : ITypeLibImporterNotifySink
{
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)]
    private static extern int LoadTypeLibEx(string szFile, int regkind, out ITypeLib pptlib);

    public static void Generate(string tlbPath, string outDll)
    {
        ITypeLib tlib;
        int hr = LoadTypeLibEx(tlbPath, 2 /* REGKIND_NONE */, out tlib);
        if (hr != 0) throw new COMException("LoadTypeLibEx failed", hr);
        var conv = new TypeLibConverter();
        AssemblyBuilder ab = conv.ConvertTypeLibToAssembly(
            tlib, outDll, TypeLibImporterFlags.None, new Uia3TlbGen(), null, null, "UIAutomationClient", null);
        ab.Save(Path.GetFileName(outDll));
    }

    public void ReportEvent(ImporterEventKind eventKind, int eventCode, string eventMsg) { }
    public Assembly ResolveRef(object typeLib) { return null; }
}
'@
    Add-Type -TypeDefinition $tlbCode
    Push-Location $scriptDir
    try {
        [Uia3TlbGen]::Generate($uiaCore, $interopDll)
    } finally {
        Pop-Location
    }
}

# Step 2: Compile aTrustAutoLogin.exe referencing native COM UIA3 interop
$outExe = Join-Path $scriptDir "aTrustAutoLogin.exe"
$sources = @(
    (Join-Path $scriptDir "src\Config.cs"),
    (Join-Path $scriptDir "src\NativeMethods.cs"),
    (Join-Path $scriptDir "src\AutoLoginEngine.cs"),
    (Join-Path $scriptDir "src\SettingsForm.cs"),
    (Join-Path $scriptDir "src\Program.cs")
)

$argsList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/platform:anycpu",
    "/codepage:65001",
    "/utf8output",
    "/out:$outExe",
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Security.dll",
    "/r:System.Runtime.Serialization.dll",
    "/r:$interopDll"
) + $sources

Write-Host "正在编译 aTrustAutoLogin.exe ..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码: $LASTEXITCODE"
}

Write-Host "编译成功: $outExe"
