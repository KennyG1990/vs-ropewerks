# Which public members of an older RopeWerks.dll are gone in a newer one? Other mods were built against them, and a call that finds nothing fails in the game. Run before every release:
#   pwsh -NoProfile -File tools/public.ps1 -Old path/to/last/RopeWerks.dll -New run/build/obj/RopeWerks/obj/Release/ref/RopeWerks.dll
# A new parameter on a public method counts as gone, also one with a default: then the old form has to stay beside it. Reads the DLLs only, runs nothing.
param([Parameter(Mandatory)][string]$Old, [Parameter(Mandatory)][string]$New)
Add-Type -Path "$env:APPDATA/Vintagestory/Lib/Mono.Cecil.dll"
function Read-Public($path) {
    $set = @{}; $m = [Mono.Cecil.ModuleDefinition]::ReadModule((Resolve-Path $path).Path)
    foreach ($t in $m.GetTypes()) {
        if (-not ($t.IsPublic -or $t.IsNestedPublic)) { continue }
        $set["type $($t.FullName)"] = 1
        foreach ($x in $t.Methods) { if ($x.IsPublic -or $x.IsFamily) { $set[$x.FullName] = 1 } }
        foreach ($x in $t.Fields) { if ($x.IsPublic) { $set[$x.FullName + $(if ($x.HasConstant) { " = $($x.Constant)" })] = 1 } }
    }
    $m.Dispose(); $set
}
$a = Read-Public $Old; $b = Read-Public $New; $gone = @($a.Keys | Where-Object { -not $b.ContainsKey($_) } | Sort-Object)
"$($a.Count) public members in the old one, $($b.Count) in the new one, $($gone.Count) gone"; $gone | ForEach-Object { "  gone: $_" }; exit [int]($gone.Count -gt 0)
