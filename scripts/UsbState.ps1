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

function Open-WiredCastStateDirectory([string]$dir) {
    $trusted=@('S-1-5-32-544','S-1-5-18')
    if(!(Test-Path -LiteralPath $dir)){
        $acl=New-Object Security.AccessControl.DirectorySecurity
        $acl.SetAccessRuleProtection($true,$false)
        $acl.SetOwner([Security.Principal.SecurityIdentifier]$trusted[0])
        foreach($id in ($trusted+'S-1-5-32-545')){
            $rights=if($id -in $trusted){'FullControl'}else{'ReadAndExecute'}
            $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new([Security.Principal.SecurityIdentifier]$id,$rights,'ContainerInherit,ObjectInherit','None','Allow'))
        }
        [IO.Directory]::CreateDirectory($dir,$acl) | Out-Null
    }
    $item=Get-Item -LiteralPath $dir -Force
    $acl=$item.GetAccessControl()
    if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or !$acl.AreAccessRulesProtected -or
       $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value -notin $trusted){throw 'Unexpected routing state directory permissions.'}
    foreach($entry in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])){
        if($entry.IdentityReference.Value -notin $trusted -and
            ($entry.FileSystemRights -band [Security.AccessControl.FileSystemRights]'Write,Delete,DeleteSubdirectoriesAndFiles,ChangePermissions,TakeOwnership')){throw 'Routing state is writable outside the administrator account.'}
    }
}
