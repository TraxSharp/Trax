$PluginId = "ReSharperPlugin.Trax"
$SolutionPath = "$PSScriptRoot\ReSharperPlugin.Trax.sln"
$SourceBasePath = "$PSScriptRoot\src\dotnet"

# vswhere ships with the Visual Studio Installer (VS 2017 15.2 and later), so it is not kept here.
$VsWherePath = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$VsWhereOutput = [xml] (& $VsWherePath -format xml -products *)
$VisualStudio = $VsWhereOutput.instances.instance |
    Where-Object { $_.channelId -match "Release" } |
    Sort-Object -Property installationVersion |
    Select-Object -Last 1

$VisualStudioBaseDirectory = $VisualStudio.installationPath
$VisualStudioMajorVersion = ($VisualStudio.installationVersion -split '\.')[0]
$VisualStudioInstanceId = $VisualStudio.instanceId
$DevEnvPath = Get-ChildItem "$VisualStudioBaseDirectory\*\IDE\devenv.exe"
$MSBuildPath = Get-ChildItem "$VisualStudioBaseDirectory\MSBuild\*\Bin\MSBuild.exe"

$OutputDirectory = "$PSScriptRoot\output"
# nuget.exe is not kept here: install it from https://www.nuget.org/downloads and put it on PATH.
$NuGetPath = "nuget.exe"

Function Invoke-Exe {
    param(
        [parameter(mandatory=$true,position=0)] [ValidateNotNullOrEmpty()] [string] $Executable,
        [Parameter(ValueFromRemainingArguments=$true)][String[]] $Arguments,
        [parameter(mandatory=$false)] [array] $ValidExitCodes = @(0)
    )

    Write-Host "> $Executable $Arguments"
    $rc = Start-Process -FilePath $Executable -ArgumentList $Arguments -NoNewWindow -Passthru
    $rc.Handle # to initialize handle according to https://stackoverflow.com/a/23797762/2684760
    $rc.WaitForExit()
    if (-Not $ValidExitCodes.Contains($rc.ExitCode)) {
        throw "'$Executable $Arguments' failed with exit code $($rc.ExitCode), valid exit codes: $ValidExitCodes"
    }
}
