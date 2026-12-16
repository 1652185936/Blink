param(
    [string]$AppPath = (Join-Path $PSScriptRoot '..\Preview\Blink.exe'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\Preview')
)
$ErrorActionPreference = 'Stop'
$app = Get-Item -LiteralPath $AppPath
$icon = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\Prototype\Blink.ico')).Path
$info = $app.VersionInfo
$version = '{0}.{1}.{2}' -f $info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart
if ($version -eq '0.0.0' -or $info.FileMajorPart -gt 255 -or $info.FileMinorPart -gt 255) {
    throw 'Build a versioned Preview\Blink.exe before creating the installer.'
}
$destination = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$target = Join-Path $destination "Blink-Setup-$version.msi"
$scratchName = '.msi-' + [guid]::NewGuid().ToString('N')
$scratch = (New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot $scratchName)).FullName
$package = Join-Path $scratch 'Blink.msi'
$installer = New-Object -ComObject WindowsInstaller.Installer
$upgradeCode = '{67C06748-63A1-48FF-9FF7-0F1D7C68782C}'
$componentId = '{E511F252-C36A-4330-9D10-673F1669A48F}'
$productCode = [guid]::NewGuid().ToString('B').ToUpperInvariant()

# Import only the ASCII schema. Insert values through Unicode COM records.
function Add-MsiTable($Name, $Columns, $Types, [string[]]$Rows = @(), [int]$Keys = 1) {
    $fields = $Columns.Split(' ')
    $kinds = $Types.Split(' ')
    if ($fields.Count -ne $kinds.Count) { throw "Invalid schema for $Name" }
    $primary = @($Name) + $fields[0..($Keys - 1)]
    $schema = @($fields -join "`t"; $kinds -join "`t"; $primary -join "`t")
    [IO.File]::WriteAllLines((Join-Path $scratch "$Name.idt"), [string[]]$schema, [Text.Encoding]::ASCII)
    $db.Import($scratch, "$Name.idt")
    $view = $db.OpenView("SELECT * FROM ``$Name``")
    $view.Execute()
    foreach ($row in $Rows) {
        $values = $row.Split('|')
        if ($values.Count -gt $fields.Count) { throw "Extra data in $Name / $row" }
        $record = $installer.CreateRecord($fields.Count)
        for ($n = 0; $n -lt $fields.Count; $n++) {
            $value = $values[$n]
            if ([string]::IsNullOrEmpty($value)) {
                if ($kinds[$n] -cmatch '^[a-z]') { throw "Missing $Name.$($fields[$n]) in $row" }
            } elseif ($kinds[$n] -match '^i') {
                $record.IntegerData($n + 1) = [int]$value
            } else {
                $record.StringData($n + 1) = $value.Replace('{bar}', '|')
            }
        }
        $view.Modify(1, $record)
    }
    $view.Close()
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
}

function Add-MsiStream($Table, $Name, $Path) {
    $view = $db.OpenView("INSERT INTO ``$Table`` (``Name``, ``Data``) VALUES (?, ?)")
    $record = $installer.CreateRecord(2)
    $record.StringData(1) = $Name
    $record.SetStream(2, $Path)
    $view.Execute($record)
    $view.Close()
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
}

function New-BlinkPackage {
    $db = $installer.OpenDatabase($package, 3)
    [IO.File]::WriteAllText((Join-Path $scratch 'cp.idt'), "`r`n`r`n936`t_ForceCodepage`r`n", [Text.Encoding]::ASCII)
    $db.Import($scratch, 'cp.idt')
    $summary = $db.SummaryInformation(10)
    $summary.Property(1) = 936
    $summary.Property(2) = 'Installation Database'
    $summary.Property(3) = "Blink $version"
    $summary.Property(4) = 'Blink'
    $summary.Property(7) = 'Intel;2052'
    $summary.Property(9) = [guid]::NewGuid().ToString('B').ToUpperInvariant()
    $summary.Property(14) = 500
    $summary.Property(15) = 10  # Compressed files, no elevation.
    $summary.Persist()

    $installKey = 'Software\1652185936\Blink\Msi'
    $runKey = 'Software\Microsoft\Windows\CurrentVersion\Run'
    Add-MsiTable Property 'Property Value' 's72 l0' @(
        'ProductName|闪记 Blink', 'Manufacturer|Blink', 'ProductLanguage|2052',
        "ProductCode|$productCode", "ProductVersion|$version", "UpgradeCode|$upgradeCode",
        'SecureCustomProperties|PREVIOUSBLINK;NEWERBLINK', 'DefaultUIFont|Regular',
        'ARPURLINFOABOUT|https://github.com/1652185936/Blink', 'ARPPRODUCTICON|Blink.ico',
        'ARPNOMODIFY|1', 'MSIRESTARTMANAGERCONTROL|DisableShutdown', "BlinkMarkerKey|$installKey"
    )
    Add-MsiTable Directory 'Directory Directory_Parent DefaultDir' 's72 S72 l255' @(
        'TARGETDIR||SourceDir', 'LocalAppDataFolder|TARGETDIR|.', 'UserApps|LocalAppDataFolder|Programs',
        'BlinkDir|UserApps|Blink', 'ProgramMenuFolder|TARGETDIR|.'
    )
    Add-MsiTable Component 'Component ComponentId Directory_ Attributes Condition KeyPath' 's72 S38 s72 i2 S255 S72' @(
        "BlinkApp|$componentId|BlinkDir|4||InstallLocation"
    )
    Add-MsiTable Feature 'Feature Feature_Parent Title Description Display Level Directory_ Attributes' 's38 S38 L64 L255 I2 i2 S72 i2' @(
        'Main||闪记 Blink||0|1||8'
    )
    Add-MsiTable FeatureComponents 'Feature_ Component_' 's38 s72' @('Main|BlinkApp') 2
    Add-MsiTable File 'File Component_ FileName FileSize Version Language Attributes Sequence' 's72 s72 l255 i4 S72 S20 I2 i2' @(
        "BlinkExe|BlinkApp|Blink.exe|$($app.Length)|$version.$($info.FilePrivatePart)||512|1"
    )
    Add-MsiTable Media 'DiskId LastSequence DiskPrompt Cabinet VolumeLabel Source' 'i2 i2 L64 S255 S32 S72' @('1|1||#Blink.cab')
    Add-MsiTable Icon 'Name Data' 's72 v0'
    Add-MsiStream Icon 'Blink.ico' $icon
    Add-MsiStream _Streams 'Blink.cab' (Join-Path $scratch 'Blink.cab')
    Add-MsiTable Shortcut 'Shortcut Directory_ Name Component_ Target Arguments Description Hotkey Icon_ IconIndex ShowCmd WkDir' 's72 s72 l128 s72 s72 S255 L255 I2 S72 I2 I2 S72' @(
        'BlinkMenu|ProgramMenuFolder|Blink{bar}闪记 Blink|BlinkApp|[#BlinkExe]||闪记 Blink||||1|BlinkDir'
    )
    Add-MsiTable RemoveFile 'FileKey Component_ FileName DirProperty InstallMode' 's72 s72 L255 s72 i2' @(
        'EmptyBlinkFolder|BlinkApp||BlinkDir|2'
    )

    # Run is never written by setup. For uninstall only, point the version marker
    # at the matching login value. The MSI-only key has its own cleanup row.
    Add-MsiTable Registry 'Registry Root Key Name Value Component_' 's72 i2 l255 L255 L0 s72' @(
        "InstallLocation|1|$installKey|Path|[BlinkDir]|BlinkApp",
        "InstallKey|1|$installKey|*||BlinkApp",
        'VersionMarker|1|[BlinkMarkerKey]|1652185936.Blink|[ProductVersion]|BlinkApp'
    )
    Add-MsiTable RegLocator 'Signature_ Root Key Name Type' 's72 i2 s255 S255 I2' @(
        "Startup|1|$runKey|1652185936.Blink|2"
    )
    # AppSearch requires a public property. Do not trust an initial command-line value.
    Add-MsiTable AppSearch 'Property Signature_' 's72 s72' @('BLINKLOGIN|Startup') 2
    Add-MsiTable CustomAction 'Action Type Source Target' 's72 i2 S72 S0' @(
        'ResetLogin|51|BLINKLOGIN|unset',
        'CheckLogin|51|BlinkCommand|"[BlinkDir]Blink.exe"',
        'CheckSilentLogin|51|BlinkSilent|"[BlinkDir]Blink.exe" --silent',
        "RemoveLogin|51|BlinkMarkerKey|$runKey"
    )

    # Each package is a major upgrade, including a rebuild of the same version.
    Add-MsiTable Upgrade 'UpgradeCode VersionMin VersionMax Language Attributes Remove ActionProperty' 's38 S20 S20 S255 i4 S255 s72' @(
        "$upgradeCode||$version||512||PREVIOUSBLINK", "$upgradeCode|$version|||2||NEWERBLINK"
    ) 5
    Add-MsiTable LaunchCondition 'Condition Description' 's255 l255' @(
        'Installed OR NOT NEWERBLINK|电脑上已经安装了更新版本的闪记。'
    )
    $start = @('FindRelatedProducts||25','LaunchConditions||100','CostInitialize||800','FileCost||900','CostFinalize||1000')
    Add-MsiTable InstallExecuteSequence 'Action Condition Sequence' 's72 S255 I2' ($start + @(
        'ResetLogin|BLINKLOGIN|49', 'AppSearch|Installed AND NOT UPGRADINGPRODUCTCODE|50',
        'InstallValidate||1400','InstallInitialize||1500','RemoveExistingProducts|PREVIOUSBLINK|1501',
        'ProcessComponents||1600','UnpublishFeatures||1800',
        'CheckLogin|BLINKLOGIN|2000','CheckSilentLogin|BLINKLOGIN|2001',
        'RemoveLogin|REMOVE~="ALL" AND NOT UPGRADINGPRODUCTCODE AND BLINKLOGIN AND (BLINKLOGIN ~= BlinkCommand OR BLINKLOGIN ~= BlinkSilent)|2002',
        'RemoveRegistryValues||2600','RemoveShortcuts||3200','RemoveFiles||3500','InstallFiles||4000',
        'CreateShortcuts||4500','WriteRegistryValues||5000','RegisterUser||6000','RegisterProduct||6100',
        'PublishFeatures||6300','PublishProduct||6400','InstallFinalize||6600'
    ))

    Add-MsiTable TextStyle 'TextStyle FaceName Size Color StyleBits' 's72 l32 i2 I4 I2' @(
        'Regular|Microsoft YaHei UI|9','Heading|Microsoft YaHei UI|13||1'
    )
    Add-MsiTable Dialog 'Dialog HCentering VCentering Width Height Attributes Title Control_First Control_Default Control_Cancel' 's72 i2 i2 i2 i2 i4 L128 s50 S50 S50' @(
        'Welcome|50|50|320|149|3|闪记 Blink|Install|Install|Cancel',
        'Finished|50|50|320|111|3|闪记 Blink|Done|Done|Done'
    )
    Add-MsiTable Control 'Dialog_ Control Type X Y Width Height Attributes Property Text Control_Next Help' 's72 s50 s20 i2 i2 i2 i2 i4 S50 L0 S50 L50' @(
        'Welcome|Name|Text|14|12|295|21|3||{\Heading}安装闪记 Blink  [ProductVersion]',
        'Welcome|Message|Text|14|40|292|34|3||仅为当前用户安装，并添加开始菜单快捷方式。升级或卸载会保留本机的记录和图片。',
        'Welcome|Directory|Text|14|78|292|30|3||[BlinkDir]',
        'Welcome|Install|PushButton|180|116|58|20|3||安装|Cancel',
        'Welcome|Cancel|PushButton|246|116|58|20|3||取消|Install',
        'Finished|Name|Text|14|12|295|21|3||{\Heading}闪记已安装',
        'Finished|Message|Text|14|40|292|29|3||从开始菜单搜索“闪记 Blink”即可打开。',
        'Finished|Done|PushButton|246|78|58|20|3||完成|Done'
    ) 2
    Add-MsiTable ControlEvent 'Dialog_ Control_ Event Argument Condition Ordering' 's72 s50 s50 l255 S255 I2' @(
        'Welcome|Install|EndDialog|Return|1|1', 'Welcome|Cancel|EndDialog|Exit|1|1', 'Finished|Done|EndDialog|Return|1|1'
    ) 5
    Add-MsiTable InstallUISequence 'Action Condition Sequence' 's72 S255 I2' ($start + @(
        'Welcome|NOT Installed|1200','ExecuteAction||1300','Finished|NOT Installed AND NOT REMOVE|-1'
    ))
    $db.Commit()
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($summary)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($db)
}

function Test-BlinkPackage {
    $db = $installer.OpenDatabase($package,0)
    $view = $db.OpenView('SELECT `Value` FROM `Property` WHERE `Property`=''ProductName''')
    $view.Execute()
    if ($view.Fetch().StringData(1) -ne '闪记 Blink') { throw 'MSI localization failed.' }
    $view.Close()
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
    $view = $db.OpenView('SELECT `Data` FROM `_Streams` WHERE `Name`=''Blink.cab''')
    $view.Execute()
    $stream = $view.Fetch()
    $cab = Join-Path $scratch 'Extracted.cab'
    $bytes = [Text.Encoding]::GetEncoding(28591).GetBytes($stream.ReadStream(1, $stream.DataSize(1), 1))
    [IO.File]::WriteAllBytes($cab, $bytes)
    $view.Close()
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($stream)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($db)
    $verify = (New-Item -ItemType Directory -Path (Join-Path $scratch 'extracted')).FullName
    & "$env:SystemRoot\System32\expand.exe" $cab '-R' $verify | Out-Null
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath (Join-Path $verify 'BlinkExe')).Hash -ne (Get-FileHash -LiteralPath $app.FullName).Hash) {
        throw 'Installed payload does not match the source executable.'
    }
}

try {
    Copy-Item -LiteralPath $app.FullName -Destination (Join-Path $scratch 'BlinkExe')
    Push-Location -LiteralPath $scratch
    try {
        & "$env:SystemRoot\System32\makecab.exe" /D CompressionType=MSZIP BlinkExe Blink.cab | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Cabinet creation failed.' }
    } finally { Pop-Location }
    New-BlinkPackage
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()
    Test-BlinkPackage
    Copy-Item -LiteralPath $package -Destination $target -Force
    Write-Output $target
} finally {
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()
    $verified = (Resolve-Path -LiteralPath $scratch).Path
    if ($verified -eq (Join-Path $PSScriptRoot $scratchName)) {
        Remove-Item -LiteralPath $verified -Recurse -Force -ErrorAction Continue
    }
}
