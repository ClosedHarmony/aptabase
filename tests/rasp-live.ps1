param([Parameter(Mandatory)][string]$FlutterSdk)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$sdk = (Resolve-Path $FlutterSdk).Path
$run = New-Item -ItemType Directory (Join-Path ([IO.Path]::GetTempPath()) ("rasp-" + [guid]::NewGuid().ToString('N')))
$network = $run.Name
$containers = @()
$oldPath = $env:PATH
function Start-RaspService($role, $image, $settings) {
    $name = "$network-$role"
    docker run --rm -d --network $network --network-alias $role --name $name @settings $image | Out-Null
    if ($LASTEXITCODE) { throw "Failed to start $role" }
    $script:containers += $name
}
try {
    Push-Location $sdk
    try {
        flutter pub get --no-example
        if ($LASTEXITCODE) { throw 'Flutter dependency resolution failed' }
        $pkg = (Get-Content .dart_tool/package_config.json -Raw | ConvertFrom-Json).packages | Where-Object name -eq tsinbei_rasp
        $env:PATH = "$(([Uri]$pkg.rootUri).LocalPath)/prebuilt/x64;$oldPath"
        docker network create $network | Out-Null
        if ($LASTEXITCODE) { throw 'Network creation failed' }
        Start-RaspService pg postgres:15-alpine @('-e','POSTGRES_USER=aptabase','-e','POSTGRES_PASSWORD=aptabase_pw')
        Start-RaspService ch clickhouse/clickhouse-server:26.8.36.3-alpine @('-e','CLICKHOUSE_USER=aptabase','-e','CLICKHOUSE_PASSWORD=aptabase_pw')
        Start-RaspService mail dockage/mailcatcher:0.8.2 @()
        $server = "$network-api"
        docker run -d --name $server --network $network -p 127.0.0.1:3000:3000 -v "${root}:/source:ro" -v "${run}:/live" -v tsinbei-nuget:/root/.nuget -e RASP_LIVE_DIR=/live mcr.microsoft.com/dotnet/sdk:10.0 bash -ec '
mkdir /work
cd /source
tar --exclude=node_modules --exclude=bin --exclude=obj --exclude=.git -cf - . | tar -xf - -C /work
cd /work
dotnet test tests/IntegrationTests --filter FullyQualifiedName~RaspTests' | Out-Null
        $containers += $server
        if ($LASTEXITCODE) { throw 'Cannot expose isolated API on localhost:3000' }
        $deadline = [datetime]::UtcNow.AddMinutes(4)
        while (!(Test-Path "$run/app.key")) {
            if ([datetime]::UtcNow -gt $deadline -or (docker inspect -f '{{.State.Running}}' $server) -ne 'true') {
                docker logs --tail 35 $server
                throw 'Isolated API did not start'
            }
            Start-Sleep -Milliseconds 750
        }
        flutter test --no-pub "--dart-define=RASP_LIVE_KEY=$run/app.key" test/rasp_live_test.dart -r expanded
        if ($LASTEXITCODE) { docker logs --tail 25 $server; throw 'Flutter delivery failed' }
        if ((docker wait $server) -ne '0') { docker logs --tail 35 $server; throw 'Server assertions failed' }
        docker logs --tail 2 $server
        Get-Content "$run/result.json"
    } finally { Pop-Location }
} finally {
    $env:PATH = $oldPath
    if ($containers.Count) { docker rm -f @containers | Out-Null }
    docker network rm $network | Out-Null
    Remove-Item -Recurse -Force -LiteralPath $run.FullName
}
