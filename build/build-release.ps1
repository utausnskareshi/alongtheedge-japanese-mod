<#
.SYNOPSIS
  Builds the distribution zip: artifacts/AlongTheEdge-JP-v<Version>.zip (+ .sha256.txt)

.DESCRIPTION
  1. Checks the working tree: no uncommitted change (git diff HEAD, and no untracked file) and every file with the line
     endings that .gitattributes gives it (git ls-files --eol), as in a fresh clone. Stops otherwise, unless -AllowDirty. Checks that
     the header of translation/ja-JP.strings names the version of Directory.Build.props (manual-install ships it as it is).
  2. Removes the previous zip and .sha256.txt of this version (a failed build leaves none that looks like its result) and
     the build output of src/ (an incremental build could keep an older translation in the exe).
  3. Publishes the patcher as one self-contained exe (includes the .NET runtime) and checks that it is the only output.
  4. Assembles README.txt, the manual-install files and the licenses (including those of the bundled .NET runtime),
     then zips everything. Entry times are the commit time in UTC and text files get fixed line endings, so the same
     commit, built from a fresh clone (or a working tree that passes step 1) with the same SDK and the same PowerShell
     (its .NET compresses the entries), gives the same zip.
  Works with Windows PowerShell 5.1 and PowerShell 7. The caller's current folder is kept.
.PARAMETER AllowDirty
  For local test builds only: uncommitted changes and line endings that differ from .gitattributes give a warning
  instead of stopping. Such a zip matches no commit; do not distribute it.
#>
[CmdletBinding()]
param(
    [switch] $AllowDirty
)

$ErrorActionPreference = 'Stop'

# Text files written into the zip: CRLF whatever the checkout has (core.autocrlf), UTF-8 with a BOM when the text is not
# plain ASCII (Notepad of older Windows 10 versions needs it for Japanese).
function Write-ZipText([string] $Path, [string] $Text) {
    $Text = $Text -replace "`r?`n", "`r`n"
    $bom = $Text -match '[^\x00-\x7F]'
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($bom)))
}

function Copy-ZipText([string] $Source, [string] $Destination) {
    Write-ZipText $Destination ([IO.File]::ReadAllText($Source, [Text.Encoding]::UTF8))
}

$repo = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $repo
try {
    # Read as UTF-8 explicitly: Windows PowerShell 5.1 would otherwise decode the BOM-less file with the ANSI code page.
    $props = [xml](Get-Content (Join-Path $repo 'Directory.Build.props') -Raw -Encoding UTF8)
    $version = $props.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    $repositoryUrl = $props.Project.PropertyGroup.RepositoryUrl | Where-Object { $_ } | Select-Object -First 1
    if (-not $version) { throw 'Version not found in Directory.Build.props' }
    Write-Host "== Along the Edge JP patch v$version =="

    # The zip has to come from what is committed: its entries are dated with the commit, and the exe is built from the
    # files of the working tree as they are (an uncommitted change, or other line endings than a fresh clone has, give
    # another exe; app.manifest, for one, is embedded byte for byte).
    function Stop-Release([string] $Problem) {
        if ($AllowDirty) {
            Write-Warning "$Problem`n(-AllowDirty: continuing. This zip matches no commit: do not distribute it.)"
        }
        else {
            throw "$Problem`nCommit or undo the changes first (or pass -AllowDirty for a local test build, which must not be distributed)."
        }
    }

    $gitOk = $false
    $changes = @()
    try {
        # Changes by content, staged or not (git status would also list a file whose size changed with its line endings
        # alone until the index is refreshed; the line endings are checked below), and the untracked files.
        $changes = @(git -C $repo diff --no-color --name-status HEAD)
        $gitOk = $LASTEXITCODE -eq 0
        if ($gitOk) {
            $changes += @(git -C $repo ls-files --others --exclude-standard | ForEach-Object { "?`t$_" })
            $gitOk = $LASTEXITCODE -eq 0
        }
    }
    catch { $gitOk = $false } # git is not installed
    if (-not $gitOk) {
        if (-not $env:SOURCE_DATE_EPOCH) { throw 'Not a git checkout (git diff failed); outside a git checkout, set SOURCE_DATE_EPOCH' }
        Write-Warning 'Not a git checkout: uncommitted changes and line endings are not checked.'
    }
    else {
        if ($changes.Count -gt 0) {
            Stop-Release ("Uncommitted changes in the working tree (? = untracked):`n" + ($changes -join "`n"))
        }

        # Each line: i/<index> w/<working tree> attr/<attributes> <TAB> path. Binary files (-text) and files without line
        # ends (none) have nothing to compare; a text file without eol in .gitattributes depends on core.autocrlf.
        $eolProblems = @(git -C $repo ls-files --eol | ForEach-Object {
                if ($_ -match '^i/\S*\s+w/(\S*)\s+attr/(.*?)\s*\t(.*)$') {
                    $tree = $Matches[1]; $attr = $Matches[2]; $path = $Matches[3]
                    $want = if ($attr -match 'eol=crlf') { 'crlf' } elseif ($attr -match 'eol=lf') { 'lf' } elseif ($attr -match '-text') { $null } else { 'an eol in .gitattributes' }
                    if ($want -and @($want, 'none', '-text', '') -notcontains $tree) { "$path (working tree: $tree, wanted: $want)" }
                }
            })
        if ($LASTEXITCODE -ne 0) { throw 'git ls-files --eol failed' }
        if ($eolProblems.Count -gt 0) {
            Stop-Release ("Line endings in the working tree differ from .gitattributes (a fresh clone has others):`n" + ($eolProblems -join "`n"))
        }
    }

    # manual-install ships translation/ja-JP.strings as it is: its header (the 2nd line) has to name this version.
    $header = @(Get-Content -LiteralPath (Join-Path $repo 'translation/ja-JP.strings') -TotalCount 2 -Encoding UTF8)
    $named = $null
    if ($header.Count -ge 2 -and $header[1] -match ' v(\S+)\s*$') { $named = $Matches[1] }
    if ($named -ne $version) {
        throw ("The header of translation/ja-JP.strings names version $(if ($named) { $named } else { '(none)' }), not $version (Directory.Build.props).`n" +
            "Change the end of its 2nd line to v$version.")
    }

    # Zip entry times: SOURCE_DATE_EPOCH, otherwise the commit time, both in UTC (a zip stores the clock time without a time
    # zone, so the committer's or the builder's time zone must not matter).
    $epoch = $env:SOURCE_DATE_EPOCH
    if (-not $epoch) {
        try { $epoch = git -C $repo log -1 --format=%ct } catch { $epoch = $null }
        $epoch = $epoch | Select-Object -First 1
        if (-not $epoch) { throw 'Cannot read the commit time (git log); outside a git checkout, set SOURCE_DATE_EPOCH' }
    }
    $seconds = 0L
    if (-not [long]::TryParse("$epoch".Trim(), [Globalization.NumberStyles]::None, [Globalization.CultureInfo]::InvariantCulture, [ref]$seconds)) {
        throw "Not a Unix time in seconds: '$epoch' (SOURCE_DATE_EPOCH or git log)"
    }
    $entryTime = [DateTimeOffset]::FromUnixTimeSeconds($seconds)

    $artifacts = Join-Path $repo 'artifacts'
    $publish = Join-Path $artifacts 'publish'
    $name = "AlongTheEdge-JP-v$version"
    $stage = Join-Path $artifacts $name
    $zip = Join-Path $artifacts "$name.zip"
    $hashFile = Join-Path $artifacts "$name.sha256.txt"

    # The previous zip and its hash go first: when this build fails, no zip of this version is left that looks like its result.
    foreach ($file in @($zip, $hashFile)) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    }
    foreach ($dir in @($publish, $stage)) {
        if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    }
    New-Item -ItemType Directory -Force $publish, $stage | Out-Null

    # A fresh build of the patcher: MSBuild decides by timestamps, so a translation file replaced by one with an older
    # timestamp would otherwise not be embedded again.
    Write-Host '-- clean src'
    foreach ($project in 'src/AlongTheEdgeJP', 'src/AlongTheEdgeJP.Core') {
        foreach ($output in 'bin', 'obj') {
            $dir = Join-Path $repo "$project/$output"
            if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
        }
    }

    Write-Host '-- publish'
    $project = Join-Path $repo 'src/AlongTheEdgeJP/AlongTheEdgeJP.csproj'
    # ContinuousIntegrationBuild: no path of this machine ends up in the exe (the same exe from any folder).
    dotnet publish $project -c Release -o $publish --nologo -p:ContinuousIntegrationBuild=true
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    $published = @(Get-ChildItem -LiteralPath $publish -Force | ForEach-Object { $_.Name })
    if ($published.Count -ne 1 -or $published[0] -ne 'AlongTheEdgeJP.exe') {
        throw "Publish should give AlongTheEdgeJP.exe only, got: $($published -join ', ')"
    }

    Write-Host '-- assemble'
    Copy-Item -LiteralPath (Join-Path $publish 'AlongTheEdgeJP.exe') $stage

    $readme = (Get-Content (Join-Path $repo 'build/README-dist.txt') -Raw -Encoding UTF8).Replace('{VERSION}', $version)
    $readme = $readme.Replace('{REPOSITORY}', $(if ($repositoryUrl) { "`n配布ページ: $repositoryUrl" } else { '' }))
    Write-ZipText (Join-Path $stage 'README.txt') $readme

    # As in the repository (UTF-8 and LF, pinned by .gitattributes): the game reads these files.
    $manual = Join-Path $stage 'manual-install'
    New-Item -ItemType Directory -Force (Join-Path $manual 'locales/ja-JP'), (Join-Path $manual 'fonts') | Out-Null
    Copy-Item (Join-Path $repo 'payload/config.json') (Join-Path $manual 'locales/ja-JP/config.json')
    Copy-Item (Join-Path $repo 'translation/ja-JP.strings') (Join-Path $manual 'locales/ja-JP/localizable.strings')
    $fonts = ((Get-Content (Join-Path $repo 'payload/config.json') -Raw -Encoding UTF8 | ConvertFrom-Json).Fonts.Filename | Sort-Object -Unique)
    foreach ($font in $fonts) { Copy-Item (Join-Path $repo "fonts/$font") (Join-Path $manual 'fonts') }

    $licenses = Join-Path $stage 'licenses'
    New-Item -ItemType Directory -Force $licenses | Out-Null
    Copy-ZipText (Join-Path $repo 'LICENSE') (Join-Path $licenses 'LICENSE.txt')
    Copy-ZipText (Join-Path $repo 'fonts/OFL.txt') (Join-Path $licenses 'OFL.txt')
    Copy-ZipText (Join-Path $repo 'THIRD-PARTY-NOTICES.md') (Join-Path $licenses 'THIRD-PARTY-NOTICES.md')

    # The exe contains the .NET runtime: ship the license and third-party notices of the runtime packs it was built from
    # (the packs the app's framework references use; the SDK also resolves packs that are not used).
    $json = dotnet msbuild $project -nologo -restore -p:Configuration=Release -t:ResolveFrameworkReferences -getItem:ResolvedRuntimePack -getItem:ResolvedFrameworkReference
    if ($LASTEXITCODE -ne 0) { throw "Could not resolve the .NET runtime packs:`n$($json -join "`n")" }
    $items = ($json | Out-String | ConvertFrom-Json).Items
    $frameworks = @($items.ResolvedFrameworkReference | ForEach-Object { $_.Identity })
    $packs = @($items.ResolvedRuntimePack | Where-Object {
            $pack = $_
            $names = @($pack.FrameworkName) + @("$($pack.AdditionalFrameworkReferences)".Split(';') | Where-Object { $_ })
            @($names | Where-Object { $frameworks -contains $_ }).Count -gt 0
        })
    if ($packs.Count -eq 0) { throw 'No .NET runtime pack found' }
    foreach ($pack in $packs) {
        $files = @(Get-ChildItem -LiteralPath $pack.PackageDirectory -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)(\.TXT)?$' })
        if (-not ($files | Where-Object { $_.Name -match '^LICENSE' })) { throw "No license file in $($pack.PackageDirectory)" }
        $target = Join-Path $licenses "dotnet\$($pack.FrameworkName)"
        New-Item -ItemType Directory -Force $target | Out-Null
        foreach ($file in $files) {
            $fileName = if ($file.Extension) { $file.Name } else { "$($file.Name).TXT" }
            Copy-Item -LiteralPath $file.FullName (Join-Path $target $fileName)
        }

        Write-Host "   $($pack.NuGetPackageId) $($pack.NuGetPackageVersion): $(($files | ForEach-Object { $_.Name }) -join ', ')"
    }

    # Not in the runtime packs, so kept in build/licenses/:
    # - the license of the .NET runtime linked into the single-file host: on Windows, Microsoft licenses the runtime of
    #   single-file apps under the .NET Library License (https://github.com/dotnet/core/blob/main/license-information-windows.md);
    # - the Apache License 2.0, which the runtime's third-party notices name without giving its text;
    # - the third-party notices of Windows Forms (https://github.com/dotnet/winforms/blob/release/10.0/THIRD-PARTY-NOTICES.TXT).
    Copy-ZipText (Join-Path $repo 'build/licenses/dotnet-library-license.txt') (Join-Path $licenses 'dotnet\dotnet-library-license.txt')
    Copy-ZipText (Join-Path $repo 'build/licenses/apache-2.0.txt') (Join-Path $licenses 'dotnet\apache-2.0.txt')
    $winFormsNotices = Join-Path $licenses 'dotnet\Microsoft.WindowsDesktop.App\THIRD-PARTY-NOTICES.TXT'
    if (-not (Test-Path -LiteralPath $winFormsNotices)) { # a later runtime pack may ship its own
        New-Item -ItemType Directory -Force (Split-Path $winFormsNotices) | Out-Null
        Copy-ZipText (Join-Path $repo 'build/licenses/winforms-third-party-notices.txt') $winFormsNotices
    }

    # Not Compress-Archive: the version bundled with Windows PowerShell 5.1 stores '\' in entry names,
    # which breaks the manual-install folders when the zip is extracted on Mac / Linux / Steam Deck.
    Add-Type -AssemblyName System.IO.Compression
    $files = [IO.Directory]::GetFiles($stage, '*', [IO.SearchOption]::AllDirectories)
    [Array]::Sort($files, [StringComparer]::Ordinal) # the same entry order on every machine
    $zipStream = [IO.File]::Open($zip, [IO.FileMode]::CreateNew)
    try {
        $archive = New-Object IO.Compression.ZipArchive($zipStream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $files) {
                $entryName = $file.Substring($stage.Length + 1).Replace('\', '/')
                $entry = $archive.CreateEntry($entryName, [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $entryTime
                $in = [IO.File]::OpenRead($file)
                $out = $entry.Open()
                try { $in.CopyTo($out) } finally { $out.Dispose(); $in.Dispose() }
                Write-Host ('   {0,12:N0}  {1}' -f (New-Object IO.FileInfo($file)).Length, $entryName)
            }
        }
        finally { $archive.Dispose() }
    }
    finally { $zipStream.Dispose() }

    $exeHash = (Get-FileHash -LiteralPath (Join-Path $stage 'AlongTheEdgeJP.exe') -Algorithm SHA256).Hash
    $zipHash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    # The sha256sum format: one line for the zip, LF.
    [IO.File]::WriteAllText($hashFile, "$zipHash  $name.zip`n", (New-Object Text.ASCIIEncoding))

    Write-Host ''
    Write-Host "zip : $zip ($([math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1)) MB, entries dated $($entryTime.ToString('yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)) UTC)"
    Write-Host "sha256(zip): $zipHash"
    Write-Host "sha256(exe): $exeHash"
}
finally {
    Pop-Location
}
