# Sends commands to the Terraria Builder mod's local listener and prints each reply.
# Usage:  powershell -File test-listener.ps1            (ping, status, say)
#         powershell -File test-listener.ps1 -Say "hi"  (custom chat message)
param(
    [int]$Port = 47821,
    [string]$Say = "Hello from the test script"
)

$requests = @(
    @{ id = 1; cmd = "ping" },
    @{ id = 2; cmd = "status" },
    @{ id = 3; cmd = "say"; args = @{ text = $Say } },
    @{ id = 4; cmd = "nonsense" }
)

try {
    $client = [System.Net.Sockets.TcpClient]::new()
    $client.Connect("127.0.0.1", $Port)
} catch {
    Write-Host "Couldn't connect to 127.0.0.1:$Port. Is tModLoader running with the mod enabled?" -ForegroundColor Red
    exit 1
}

$stream = $client.GetStream()
$utf8 = [System.Text.UTF8Encoding]::new($false)
$writer = [System.IO.StreamWriter]::new($stream, $utf8); $writer.AutoFlush = $true; $writer.NewLine = "`n"
$reader = [System.IO.StreamReader]::new($stream, $utf8)
$client.ReceiveTimeout = 15000

foreach ($r in $requests) {
    $json = $r | ConvertTo-Json -Compress
    Write-Host "> $json" -ForegroundColor DarkGray
    $writer.WriteLine($json)
    Write-Host "< $($reader.ReadLine())"
}

$client.Close()
