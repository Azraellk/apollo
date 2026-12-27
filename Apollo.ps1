<#
Installs, updates and customizes Apollo, a browser based on Helium.

Run it without options to get the setup window. Options are for scripting:
  .\Apollo.ps1 -Install -Color '#FF0055' -Mode Dark -ImportHelium
  .\Apollo.ps1 -Customize -Color '#00A3FF'
  .\Apollo.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [switch]$Install,
    [switch]$Customize,
    [switch]$ImportHelium,
    [switch]$Uninstall,
    [string]$Color,
    [ValidateSet('System', 'Light', 'Dark')][string]$Mode,
    [ValidateSet('Soft', 'Neutral', 'Vibrant', 'Expressive')][string]$Style,
    [switch]$MatchIcon,
    [string]$InstallDir = "$env:LOCALAPPDATA\Programs\Apollo",
    [string]$DataDir = "$env:LOCALAPPDATA\imput\Apollo\User Data",
    [string]$HeliumData = "$env:LOCALAPPDATA\imput\Helium\User Data",
    [string]$HeliumZip,
    [switch]$NoShortcuts
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$modes = @{ System = 0; Light = 1; Dark = 2 }
$styles = @{ Soft = 1; Neutral = 2; Vibrant = 3; Expressive = 4 }
$defaultColor = '#FF0055'
$marker = Join-Path $InstallDir 'apollo.json'
$lookFile = Join-Path (Split-Path $DataDir) 'apollo-look.json' # last choices, so the window can show them again
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Apollo'
$startMenu = [Environment]::GetFolderPath('Programs')
$desktop = [Environment]::GetFolderPath('Desktop')

Add-Type -AssemblyName System.Drawing, System.Web.Extensions
if (-not ('ApolloPatcher' -as [type])) {
    Add-Type -TypeDefinition ([IO.File]::ReadAllText("$PSScriptRoot\src\ApolloPatcher.cs")) -ReferencedAssemblies System.Drawing, System.Web.Extensions
}

function Write-Step($text) { Write-Host "  $text" }

function ConvertTo-Argb([string]$hex) {
    if ($hex -notmatch '^#?[0-9a-fA-F]{6}$') { throw "'$hex' is not a color. Use six digits, like #FF0055." }
    [Drawing.ColorTranslator]::FromHtml('#' + $hex.TrimStart('#')).ToArgb()
}

function Get-Running([string]$folder) {
    $prefix = $folder.TrimEnd('\') + '\'
    @(Get-Process chrome -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($prefix, 'OrdinalIgnoreCase') })
}

function Assert-Closed([string]$name, [string]$folder) {
    if ((Get-Running $folder).Count) { throw "$name is open. Close all its windows, then try again." }
}

# ---------- Look ----------

function Get-Look {
    $look = @{ Color = $defaultColor; Mode = 'Dark'; Style = 'Vibrant' }
    try {
        $saved = Get-Content $lookFile -Raw -ErrorAction Stop | ConvertFrom-Json
        [void](ConvertTo-Argb $saved.Color)
        if ($modes.ContainsKey($saved.Mode) -and $styles.ContainsKey($saved.Style)) {
            $look = @{ Color = $saved.Color; Mode = $saved.Mode; Style = $saved.Style }
        }
    }
    catch { } # nothing saved yet, or the file was damaged
    $look
}

function Set-Look {
    if (-not ($Color -or $Mode -or $Style)) { return }
    Assert-Closed 'Apollo' $InstallDir
    $values = [ordered]@{}
    # Chromium is moving these settings to new names, so write both.
    foreach ($n in '', '2') {
        if ($Color) {
            $values["browser.theme.user_color$n"] = [string](ConvertTo-Argb $Color)
            $values["browser.theme.is_grayscale$n"] = 'false'
        }
        if ($Mode) { $values["browser.theme.color_scheme$n"] = [string]$modes[$Mode] }
        if ($Style) { $values["browser.theme.color_variant$n"] = [string]$styles[$Style] }
        elseif ($Color) { $values["browser.theme.color_variant$n"] = [string]$styles.Vibrant }
    }
    if ($Color) {
        $values['browser.theme.follows_system_colors'] = 'false'
        $values['extensions.theme.id'] = '"user_color_theme_id"'
    }

    $profiles = @(Get-ChildItem $DataDir -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path "$($_.FullName)\Preferences" } | ForEach-Object FullName)
    if (-not $profiles) {
        $profiles = @("$DataDir\Default")
        New-Item -ItemType Directory -Force $profiles[0] | Out-Null
    }
    foreach ($p in $profiles) {
        $file = "$p\Preferences"
        $text = '{}'
        if (Test-Path $file) {
            $text = [IO.File]::ReadAllText($file)
            Copy-Item $file "$file.before-apollo" -Force
        }
        [IO.File]::WriteAllText($file, [ApolloPatcher]::EditPreferences($text, @($values.Keys), @($values.Values)))
    }
    $look = Get-Look
    if ($Color) { $look.Color = $Color }
    if ($Mode) { $look.Mode = $Mode }
    if ($Style) { $look.Style = $Style }
    $look | ConvertTo-Json | Set-Content $lookFile -Encoding UTF8
    Write-Step "Look saved for $($profiles.Count) profile(s)."
}

# ---------- Helium data ----------

function Copy-HeliumData {
    if (-not (Test-Path "$HeliumData\Local State")) { throw "No Helium data found in $HeliumData." }
    Assert-Closed 'Helium' (Split-Path $HeliumData)
    Assert-Closed 'Apollo' $InstallDir
    if (Test-Path $DataDir) {
        $old = "$DataDir.backup-$(Get-Date -Format yyyyMMdd-HHmmss)"
        Move-Item -LiteralPath $DataDir $old
        Write-Step "Your previous Apollo data was kept in $old"
    }
    # Caches are rebuilt by the browser. Everything else is copied; Helium's own files are only read.
    $skipDirs = 'Cache', 'Code Cache', 'GPUCache', 'GrShaderCache', 'ShaderCache', 'DawnGraphiteCache',
        'DawnWebGPUCache', 'GraphiteDawnCache', 'Crashpad', 'component_crx_cache', 'extensions_crx_cache'
    & robocopy.exe $HeliumData $DataDir /E /COPY:DAT /DCOPY:DAT /R:2 /W:1 /NFL /NDL /NJH /NJS /NP /XD $skipDirs /XF lockfile 'Singleton*' | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying your Helium data failed (robocopy code $LASTEXITCODE). Helium itself was not changed." }
    $global:LASTEXITCODE = 0
    $mb = [math]::Round((Get-ChildItem $DataDir -Recurse -File -Force | Measure-Object Length -Sum).Sum / 1MB)
    Write-Step "Copied your Helium data ($mb MB). Helium still has its own copy."
}

# ---------- App ----------

function Get-Helium([string]$work) {
    if ($HeliumZip) { return @{ Zip = (Resolve-Path $HeliumZip).Path; Version = 'local' } }
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    $arch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64' -or $env:PROCESSOR_ARCHITEW6432 -eq 'ARM64') { 'arm64' } else { 'x64' }
    $release = Invoke-RestMethod 'https://api.github.com/repos/imputnet/helium-windows/releases/latest' -UserAgent 'apollo-setup'
    $asset = $release.assets | Where-Object name -Like "*_$arch-windows.zip" | Select-Object -First 1
    if (-not $asset -or $asset.digest -notmatch '^sha256:([0-9a-f]{64})$') { throw 'Could not find a verifiable Helium download.' }
    $expected = $Matches[1]
    $zip = "$work\helium.zip"
    Write-Step "Downloading Helium $($release.tag_name) ($([math]::Round($asset.size / 1MB)) MB)..."
    & curl.exe -L --fail --silent --show-error --retry 2 -o $zip $asset.browser_download_url
    if ($LASTEXITCODE) { throw 'The download failed. Check your connection and try again.' }
    if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $expected) { throw 'The download does not match its checksum, so it was not used.' }
    @{ Zip = $zip; Version = $release.tag_name }
}

function Install-App {
    Assert-Closed 'Apollo' $InstallDir
    if ((Test-Path $InstallDir) -and -not (Test-Path $marker) -and (Get-ChildItem $InstallDir -Force)) {
        throw "$InstallDir already contains something that is not Apollo."
    }
    $work = Join-Path ([IO.Path]::GetTempPath()) "apollo-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory $work | Out-Null
    $new = "$InstallDir.new"
    try {
        $helium = Get-Helium $work
        Write-Step 'Unpacking...'
        New-Item -ItemType Directory "$work\app" | Out-Null
        & tar.exe -xf $helium.Zip -C "$work\app"
        if ($LASTEXITCODE) { throw 'The Helium download could not be unpacked.' }
        $app = Get-ChildItem "$work\app" -Recurse -Filter chrome.dll | Select-Object -First 1 -ExpandProperty DirectoryName
        if (-not $app) { throw 'The Helium download has an unexpected layout.' }

        Write-Step 'Turning it into Apollo...'
        $accent = ConvertTo-Argb $(if ($Color) { $Color } else { $defaultColor })
        $tint = if ($MatchIcon) { $accent } else { 0 }
        $logo = [ApolloPatcher]::LoadLogo("$PSScriptRoot\assets\logo.png", $tint)
        # Helium's updater would install Helium, and the .sig files belong to the unmodified programs.
        Remove-Item "$app\helium_update_helper.exe", "$app\*.sig" -ErrorAction SilentlyContinue
        foreach ($f in Get-ChildItem $app -File | Where-Object Name -Match '^(chrome.*|elevat.*|notification_helper)\.(exe|dll)$') {
            $useLogo = if ($f.Name -in 'chrome.exe', 'chrome.dll') { $logo } else { $null }
            Write-Verbose ([ApolloPatcher]::PatchProgram($f.FullName, $useLogo))
        }
        $names = 0
        foreach ($f in Get-ChildItem "$app\locales" -Filter *.pak) { $names += [ApolloPatcher]::RenameInPak($f.FullName) }
        $logos = 0
        foreach ($f in Get-ChildItem $app -Filter *.pak) { $logos += [ApolloPatcher]::PatchPak($f.FullName, $logo, $accent) }
        Write-Verbose "$names names in language files, $logos logo images and pages"
        if (-not $names -or -not $logos) { Write-Warning 'Some Helium names or logos were not found. Apollo will work but may still show them.' }

        New-Item -ItemType Directory -Force "$app\setup\src", "$app\setup\assets" | Out-Null
        Copy-Item "$PSScriptRoot\Apollo.ps1", "$PSScriptRoot\LICENSE" "$app\setup"
        Copy-Item "$PSScriptRoot\src\ApolloPatcher.cs" "$app\setup\src"
        Copy-Item "$PSScriptRoot\assets\logo.png" "$app\setup\assets"
        @{ helium = $helium.Version; installed = (Get-Date -Format s) } | ConvertTo-Json | Set-Content "$app\apollo.json" -Encoding UTF8

        New-Item -ItemType Directory -Force (Split-Path $InstallDir) | Out-Null
        if (Test-Path $new) { Remove-Item -LiteralPath $new -Recurse -Force }
        Move-Item -LiteralPath $app $new
        if (Test-Path $InstallDir) { Remove-Item -LiteralPath $InstallDir -Recurse -Force }
        Move-Item -LiteralPath $new $InstallDir
    }
    finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }

    if (-not $NoShortcuts) { Add-Shortcuts $helium.Version }
    Write-Step "Apollo is installed in $InstallDir"
}

function Add-Shortcuts([string]$version) {
    $exe = "$InstallDir\chrome.exe"
    $ps = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
    $run = "-NoProfile -ExecutionPolicy Bypass -File `"$InstallDir\setup\Apollo.ps1`""
    # Must equal the ID Apollo gives its own windows, or a pinned shortcut gets a second taskbar button.
    $appId = 'Apollo.' + [ApolloPatcher]::UserId([Security.Principal.WindowsIdentity]::GetCurrent().User.Value)
    foreach ($folder in $startMenu, $desktop) {
        [ApolloPatcher]::Shortcut("$folder\Apollo.lnk", $exe, '', $exe, 'Browse the web', $appId)
    }
    [ApolloPatcher]::Shortcut("$startMenu\Customize Apollo.lnk", $ps, $run, $exe, 'Change colors, update Apollo or bring over Helium data', '')
    New-Item $uninstallKey -Force | Out-Null
    $info = @{ DisplayName = 'Apollo'; DisplayVersion = $version; DisplayIcon = $exe; InstallLocation = $InstallDir; UninstallString = "`"$ps`" $run -Uninstall" }
    foreach ($k in $info.Keys) { Set-ItemProperty $uninstallKey $k $info[$k] }
    Set-ItemProperty $uninstallKey NoModify 1 -Type DWord
}

function Uninstall-App {
    if (-not (Test-Path $marker)) { throw "Apollo was not found in $InstallDir." }
    Assert-Closed 'Apollo' $InstallDir
    Set-Location $env:TEMP
    Remove-Item -LiteralPath $InstallDir -Recurse -Force
    foreach ($l in "$startMenu\Apollo.lnk", "$startMenu\Customize Apollo.lnk", "$desktop\Apollo.lnk", $uninstallKey) {
        if (Test-Path $l) { Remove-Item $l -Recurse -Force }
    }
    Write-Step "Apollo was removed. Your bookmarks, history and settings are still in $DataDir"
}

# ---------- Window ----------

function Show-Window {
    Add-Type -AssemblyName System.Windows.Forms
    [Windows.Forms.Application]::EnableVisualStyles()
    $installed = Test-Path $marker
    $hasHelium = Test-Path "$HeliumData\Local State"
    $look = Get-Look
    $state = @{ Color = $look.Color; Action = $null }

    $form = New-Object Windows.Forms.Form -Property @{
        Text = 'Apollo'; ClientSize = '440,500'; StartPosition = 'CenterScreen'; FormBorderStyle = 'FixedDialog'
        MaximizeBox = $false; BackColor = '#17171A'; ForeColor = 'White'; Font = (New-Object Drawing.Font 'Segoe UI', 10)
    }
    $label = { param($text, $x, $y, $w, $h)
        $l = New-Object Windows.Forms.Label -Property @{ Text = $text; Left = $x; Top = $y; Width = $w; Height = $h }
        $form.Controls.Add($l); $l }

    $logo = [ApolloPatcher]::LoadLogo("$PSScriptRoot\assets\logo.png", 0)
    $picture = New-Object Windows.Forms.PictureBox -Property @{ Left = 24; Top = 22; Width = 64; Height = 64; Image = [ApolloPatcher]::Render($logo, 64) }
    $form.Controls.Add($picture)
    $form.Icon = [Drawing.Icon]::FromHandle([ApolloPatcher]::Render($logo, 32).GetHicon())
    (& $label 'Apollo' 102 22 300 36).Font = New-Object Drawing.Font 'Segoe UI Semibold', 18
    (& $label $(if ($installed) { 'Change the look, or update.' } else { 'Pick a look, then install.' }) 104 60 310 24).ForeColor = '#A9A9B2'

    [void](& $label 'Color' 24 106 200 22)
    $preview = New-Object Windows.Forms.Panel -Property @{ Left = 24; Top = 176; Width = 392; Height = 8; BackColor = $look.Color }
    $form.Controls.Add($preview)
    $pick = { param($hex) $state.Color = $hex; $preview.BackColor = $hex }
    $x = 24
    $presets = [ordered]@{ Apollo = '#FF0055'; Orange = '#FF6A00'; Gold = '#E0A100'; Green = '#12A150'; Teal = '#00A3A3'; Blue = '#2F6BFF'; Purple = '#8B3DFF'; Gray = '#6B7280' }
    foreach ($c in $presets.GetEnumerator()) {
        $b = New-Object Windows.Forms.Button -Property @{ Left = $x; Top = 132; Width = 34; Height = 34; BackColor = $c.Value; FlatStyle = 'Flat'; Tag = $c.Value; AccessibleName = $c.Key }
        $b.FlatAppearance.BorderSize = 0
        $b.Add_Click({ & $pick $this.Tag })
        $form.Controls.Add($b)
        $x += 40
    }
    $custom = New-Object Windows.Forms.Button -Property @{ Left = $x; Top = 132; Width = 72; Height = 34; Text = 'Other'; FlatStyle = 'Flat' }
    $custom.Add_Click({
        $d = New-Object Windows.Forms.ColorDialog -Property @{ FullOpen = $true; Color = $preview.BackColor }
        if ($d.ShowDialog() -eq 'OK') { & $pick ('#{0:X2}{1:X2}{2:X2}' -f $d.Color.R, $d.Color.G, $d.Color.B) }
    })
    $form.Controls.Add($custom)

    $choice = { param($items, $x, $y, $selected)
        $c = New-Object Windows.Forms.ComboBox -Property @{ Left = $x; Top = $y; Width = 188; DropDownStyle = 'DropDownList' }
        $c.Items.AddRange($items); $c.SelectedItem = $selected; $form.Controls.Add($c); $c }
    [void](& $label 'Mode' 24 204 180 22)
    $modeBox = & $choice @('System', 'Light', 'Dark') 24 228 $look.Mode
    [void](& $label 'Color style' 228 204 180 22)
    $styleBox = & $choice @('Soft', 'Neutral', 'Vibrant', 'Expressive') 228 228 $look.Style

    $check = { param($text, $y, $on, $enabled)
        $c = New-Object Windows.Forms.CheckBox -Property @{ Text = $text; Left = 24; Top = $y; Width = 392; Height = 26; Checked = $on; Enabled = $enabled }
        $form.Controls.Add($c); $c }
    $iconBox = & $check 'Paint the app icon in this color too' 274 $false $true
    $dataBox = & $check 'Copy my data from Helium' 304 ($hasHelium -and -not $installed) $hasHelium
    $note = & $label 'Bookmarks, history, logins, extensions and settings. Close Helium first; it keeps its own copy. Any existing Apollo data is set aside.' 42 332 374 44
    $note.ForeColor = '#A9A9B2'; $note.Font = New-Object Drawing.Font 'Segoe UI', 9

    $button = { param($text, $y, $color, $action)
        $b = New-Object Windows.Forms.Button -Property @{ Left = 24; Top = $y; Width = 392; Height = 42; Text = $text; FlatStyle = 'Flat'; BackColor = $color; Tag = $action }
        $b.FlatAppearance.BorderSize = 0
        $b.Add_Click({ $state.Action = $this.Tag; $form.Close() })
        $form.Controls.Add($b); $b }
    if ($installed) {
        $form.AcceptButton = & $button 'Save look' 390 '#D10046' 'Customize'
        [void](& $button 'Update Apollo and save look' 440 '#2B2B31' 'Install')
    }
    else { $form.AcceptButton = & $button 'Install Apollo' 414 '#D10046' 'Install' }

    [void]$form.ShowDialog()
    $state.Mode = $modeBox.SelectedItem
    $state.Style = $styleBox.SelectedItem
    $state.MatchIcon = $iconBox.Checked
    $state.Import = $dataBox.Checked
    $state
}

# ---------- Run ----------

$interactive = -not ($Install -or $Customize -or $ImportHelium -or $Uninstall)
try {
    if ($Color) { [void](ConvertTo-Argb $Color) }
    if ($interactive) {
        $choice = Show-Window
        if (-not $choice.Action) { return }
        $Color = $choice.Color; $Mode = $choice.Mode; $Style = $choice.Style
        $MatchIcon = $choice.MatchIcon; $ImportHelium = $choice.Import
        if ($choice.Action -eq 'Install') { $Install = $true } else { $Customize = $true }
    }
    Write-Host "`nApollo`n"
    if ($Uninstall) { Uninstall-App; return }
    # Check before the long download, so nobody waits only to be told to close a window.
    if ($ImportHelium) { Assert-Closed 'Helium' (Split-Path $HeliumData) }
    if ($Install) { Install-App }
    if ($ImportHelium) { Copy-HeliumData }
    Set-Look
    Write-Host "`nDone.`n"
    if ($interactive) { Start-Process "$InstallDir\chrome.exe" }
}
catch {
    Write-Host "`n$($_.Exception.Message)`n" -ForegroundColor Red
    if ($interactive) { Read-Host 'Press Enter to close' | Out-Null }
    exit 1
}
