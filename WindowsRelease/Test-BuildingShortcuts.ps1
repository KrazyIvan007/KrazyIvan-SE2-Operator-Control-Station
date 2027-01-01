#requires -Version 7.2
param([Parameter(Mandatory)][string]$Game)
$ErrorActionPreference="Stop"
$folder=Join-Path (Split-Path -Parent (Get-Item $Game).FullName) "GameData/Vanilla/Content/MainMenuData/Input"
$mapping=(Get-Content -Raw "$folder/ActionControlMapping.def" | ConvertFrom-Json -AsHashtable)['$Value'].ControlsPerAction
if(!$mapping.Count){throw "Missing SE2 action mapping for $Game"}
# Keep synchronized with BindingReview.CheckBuildingInputs. Double press also competes with a native single.
$defaults=@("Shift","Alt","Alt+Control","Control+Shift")
$plain=0
function Test-InputChord($control,$action) {
    if(!$control){return}
    if($control['$Value']){$control=$control['$Value']}
    if($control.PositiveControl){Test-InputChord $control.PositiveControl $action}
    if($control.NegativeControl){Test-InputChord $control.NegativeControl $action}
    $main=$control.MainInput ?? $control
    if($main.InputId -ne "Mouse::Middle"){return}
    $mods=@($control.Modifiers | Where-Object {$_} | ForEach-Object { $_.InputId -replace '^Keyboard::(Left|Right)?','' -replace '^Ctrl$','Control' }|Sort-Object -Unique) -join "+"
    if(!$mods){$script:plain++;return}
    if($mods -in $defaults){throw "SE2 $action now uses $mods + Middle Click. Review and reassign the OCS default before release."}
}
foreach($entry in $mapping.GetEnumerator()){foreach($control in $entry.Value){Test-InputChord $control $entry.Key}}
foreach($file in Get-ChildItem "$folder/Inputs" -Recurse -Filter *.def){
    $row=(Get-Content -Raw -LiteralPath $file.FullName|ConvertFrom-Json -AsHashtable)['$Value']
    if(!$row.Guid -or $mapping.Contains($row.Guid)){continue}
    foreach($control in $row.DefaultInputControls){Test-InputChord $control $file.BaseName}
}
"Building shortcuts checked against $Game. No exact collisions. $plain unmodified middle-click assignments."
