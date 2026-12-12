# Both Windows PowerShell 5.1 and PowerShell 7 must restore the same value kinds.
function Read-UsbSnapshot([string]$Json,[int]$Count) {
    $values = ConvertFrom-Json -InputObject $Json -ErrorAction Stop
    if ($null -eq $values -or $values.Count -ne $Count) {throw 'Incomplete saved USB configuration.'}
    foreach ($v in $values) {
        if ($v.Present -isnot [bool]) {throw 'Invalid saved USB presence flag.'}
        if ($v.Present -and ($v.Type -isnot [string] -or $v.Type -notin 'String','ExpandString','Binary','DWord','MultiString','QWord')) {
            throw 'Invalid saved USB registry value kind.'
        }
    }
    return ,$values
}

function Restore-UsbValues($Bindings,[string]$Json) {
    $values=Read-UsbSnapshot $Json $Bindings.Count
    for($i=0;$i -lt $Bindings.Count;$i++){
        $path,$name=$Bindings[$i]
        $v=$values[$i]
        if($v.Present){
            $kind=[Microsoft.Win32.RegistryValueKind]$v.Type
            $value=switch($kind){
                Binary {,([byte[]]$v.Data)}
                MultiString {,([string[]]$v.Data)}
                DWord {[int]$v.Data}
                QWord {[long]$v.Data}
                default {[string]$v.Data}
            }
            New-ItemProperty -LiteralPath $path -Name $name -PropertyType $kind -Value $value -Force -ErrorAction Stop | Out-Null
        }elseif((Get-Item -LiteralPath $path -ErrorAction Stop).GetValueNames() -contains $name){
            Remove-ItemProperty -LiteralPath $path -Name $name -ErrorAction Stop
        }
    }
}

function Get-Snapshot($bindings){
    $values=foreach($pair in $bindings){
        $key=Get-Item -LiteralPath $pair[0];$name=$pair[1];$exists=$key.GetValueNames() -contains $name
        [pscustomobject]@{Present=$exists;Data=$key.GetValue($name);Type=if($exists){$key.GetValueKind($name).ToString()}}
    }
    ConvertTo-Json -InputObject @($values) -Compress
}
