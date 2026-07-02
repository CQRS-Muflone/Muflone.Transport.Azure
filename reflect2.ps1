Add-Type -AssemblyName System.Reflection.MetadataLoadContext -ErrorAction SilentlyContinue
$pkg = "C:\Users\acr\.nuget\packages\muflone\10.2.2\lib\net10.0"
$runtime = [System.IO.Path]::GetDirectoryName([object].Assembly.Location)
$paths = @()
$paths += Get-ChildItem $pkg -Filter *.dll | ForEach-Object { $_.FullName }
$paths += Get-ChildItem $runtime -Filter *.dll | ForEach-Object { $_.FullName }
$resolver = [System.Reflection.PathAssemblyResolver]::new([string[]]$paths)
$mlc = [System.Reflection.MetadataLoadContext]::new($resolver)
$asm = $mlc.LoadFromAssemblyPath("$pkg\Muflone.dll")
$all = $asm.GetTypes()
Write-Output "TOTAL TYPES: $($all.Count)"
$names = @('MessageSubscriberBase`1','HandlerSubscription`1','IMessageSubscriber','MessageHandlersStarter','SubscriptionConfiguration','IConsumer')
foreach ($n in $names) {
  $t = $all | Where-Object { $_.Name -eq $n } | Select-Object -First 1
  if (-not $t) { Write-Output "NOT FOUND: $n"; continue }
  Write-Output "===== $($t.FullName)  base=$($t.BaseType) ====="
  Write-Output "Interfaces: $((($t.GetInterfaces() | ForEach-Object { $_.Name }) -join ', '))"
  Write-Output "-- Constructors --"
  $t.GetConstructors() | ForEach-Object { Write-Output ("ctor(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name + ' ' + $_.Name }) -join ', ') + ")") }
  Write-Output "-- Methods (decl only) --"
  $t.GetMethods('Instance,Public,NonPublic,DeclaredOnly') | Where-Object { ($_.IsFamily -or $_.IsPublic -or $_.IsFamilyOrAssembly) -and -not $_.IsSpecialName } | ForEach-Object { Write-Output ($_.ReturnType.Name + ' ' + $_.Name + '(' + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name + ' ' + $_.Name }) -join ', ') + ')' + $(if($_.IsAbstract){' [abstract]'}elseif($_.IsVirtual){' [virtual]'}else{''})) }
  Write-Output "-- Properties (decl only) --"
  $t.GetProperties('Instance,Public,NonPublic,DeclaredOnly') | ForEach-Object { Write-Output ($_.PropertyType.Name + ' ' + $_.Name) }
  Write-Output ""
}
$mlc.Dispose()
