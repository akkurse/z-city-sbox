<#
.SYNOPSIS
    Links official Z-City Garry's Mod Steam Workshop GMA addons into garrysmod/cache/sbox_zcity
    using zero-byte NTFS hardlinks so s&box's built-in SourceEngine (gmod) mount sees them directly
    under mount://gmod/ without duplicating 2.4 GB of files.
#>
param(
    [string]$SteamRoot = "C:\Program Files (x86)\Steam"
)

$wsRoot = Join-Path $SteamRoot "steamapps\workshop\content\4000"
$dest = Join-Path $SteamRoot "steamapps\common\GarrysMod\garrysmod\cache\sbox_zcity"

if (-not (Test-Path (Join-Path $SteamRoot "steamapps\common\GarrysMod\garrysmod"))) {
    Write-Error "Garry's Mod not found under $SteamRoot. Pass -SteamRoot to specify your Steam library path."
    exit 1
}

New-Item -ItemType Directory -Force -Path $dest | Out-Null

$addons = @(
    @{ Id = "3657294321"; Name = "3657294321_zcity_content.gma"; Label = "Z-City Content (official)" },
    @{ Id = "3257937532"; Name = "3257937532_zcity_appearance.gma"; Label = "Zcity appearance content (official)" }
)

foreach ($a in $addons) {
    $dir = Join-Path $wsRoot $a.Id
    if (-not (Test-Path $dir)) {
        Write-Warning "Missing Workshop addon $($a.Id) ($($a.Label)). Subscribe at https://steamcommunity.com/sharedfiles/filedetails/?id=$($a.Id)"
        continue
    }
    $gma = Get-ChildItem $dir -Filter "*.gma" | Sort-Object Length -Descending | Select-Object -First 1
    if (-not $gma) {
        Write-Warning "No .gma found inside $dir"
        continue
    }
    $target = Join-Path $dest $a.Name
    if (Test-Path $target) {
        Write-Host "[OK] Already linked: $($a.Name) -> $($gma.FullName)"
    } else {
        New-Item -ItemType HardLink -Path $target -Target $gma.FullName | Out-Null
        Write-Host "[LINKED] $($a.Name) -> $($gma.FullName) (0 extra bytes)"
    }
}
Write-Host "Done! Restart s&box (or refresh the gmod mount) to load all authentic Z-City models, textures, and sounds."
