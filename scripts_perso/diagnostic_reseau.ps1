Write-Output "=== Interfaces réseau actives ==="
Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -ne "127.0.0.1" } |
    Format-Table InterfaceAlias, IPAddress, PrefixLength -AutoSize

Write-Output "=== Passerelle par défaut ==="
Get-NetRoute -DestinationPrefix "0.0.0.0/0" |
    Select-Object InterfaceAlias, NextHop, RouteMetric | Format-Table -AutoSize

Write-Output "=== Test de connectivité (1.1.1.1 & christitus.com) ==="
$ping1 = Test-NetConnection -ComputerName "1.1.1.1" -Port 443 -WarningAction SilentlyContinue
Write-Output ("Cloudflare (1.1.1.1:443) : " + ($(if ($ping1.TcpTestSucceeded) { "OK" } else { "ECHEC" })))
$ping2 = Test-NetConnection -ComputerName "christitus.com" -Port 443 -WarningAction SilentlyContinue
Write-Output ("christitus.com (443)     : " + ($(if ($ping2.TcpTestSucceeded) { "OK" } else { "ECHEC" })))
