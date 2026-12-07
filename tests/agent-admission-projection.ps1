$ErrorActionPreference = 'Stop'

# Deterministic real-host test: BrowserIntegrationBase -> MessageService -> AgentWorker
# -> AgentChatView. The test-only plugin never creates an Electron session.
$root = Split-Path -Parent $PSScriptRoot
$temp = Join-Path ([IO.Path]::GetTempPath()) ('mezhs-agent-admission-e2e-' + [Guid]::NewGuid().ToString('N'))
$agentOutput = Join-Path $root 'src\Mezhs.Agent.Api\bin\Release\net10.0'
$hostDll = Join-Path $agentOutput 'Mezhs.Agent.Api.dll'
$agent = $null
$baseUrl = 'http://127.0.0.1:5397'

function Assert([bool]$condition, [string]$description) {
    if (-not $condition) { throw $description }
}
function Until([scriptblock]$check, [string]$description, [int]$timeout = 12) {
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds($timeout)
    do {
        if (& $check) { return }
        Start-Sleep -Milliseconds 75
    } while ([DateTimeOffset]::UtcNow -lt $deadline)
    throw "Timed out: $description"
}
function Post([string]$route, [hashtable]$data) {
    Invoke-RestMethod -Method Post -Uri "$baseUrl$route" -ContentType 'application/json' -Body ($data | ConvertTo-Json -Depth 8)
}
function Get([string]$route) {
    try {
        Invoke-RestMethod -Method Get -Uri "$baseUrl$route"
    } catch {
        throw "GET $route failed: $($_.Exception.Message)"
    }
}
function ProbeFile([string]$connection, [string]$messageId, [string]$suffix) {
    Join-Path $temp "$connection-$messageId.$suffix"
}
function Release([string]$connection, [string]$messageId) {
    [IO.File]::WriteAllText((ProbeFile $connection $messageId 'release'), 'release')
}
function Get-AgentMessage([string]$chatId, [string]$executionId) {
    $prefix = "[ME$([char]0x017D)S AGENT EXECUTION $executionId]"
    # Invoke-RestMethod in Windows PowerShell may emit a JSON array as one pipeline
    # object. Enumerate its returned value explicitly before examining each message.
    $response = Get "/v1/agent-chats/$chatId/messages"
    $matches = @(
        foreach ($message in $response) {
            if ($message.role -eq 'user' -and
                $null -ne $message.content -and
                $message.content.StartsWith($prefix, [StringComparison]::Ordinal)) {
                $message
            }
        }
    )
    Assert ($matches.Count -le 1) "Multiple Agent model messages have the same execution envelope: $executionId"
    if ($matches.Count -eq 1) {
        return $matches[0]
    }
}
function Projection([string]$chatId) { (Get "/v1/agent-chats/$chatId").executionStatus }
function Await-Projection([string]$chatId, [string]$expected, [int]$timeout = 12) {
    Until { (Projection $chatId) -eq $expected } "Agent $chatId effective $expected" $timeout
    $detail = Get "/v1/agent-chats/$chatId"
    $list = @(Get '/v1/agent-chats')
    $matching = @($list | Where-Object { $_.chatId -eq $chatId })
    Assert ($matching.Count -eq 1 -and $matching[0].executionStatus -eq $expected -and
        $matching[0].executionStatusId -eq $detail.executionStatusId -and
        $matching[0].admissionWaitReason -eq $detail.admissionWaitReason -and
        $matching[0].admissionMaxParallel -eq $detail.admissionMaxParallel) "Agent list and detail disagree at $expected for $chatId."
    if ($expected -ne 'Waiting') {
        Assert ($null -eq $detail.admissionWaitReason -and $null -eq $detail.admissionMaxParallel) "Non-Waiting Agent exposed stale admission details."
    }
}
function Await-Execution([string]$id, [string]$expected) {
    Until { (Get "/v1/executions/$id").status -eq $expected } "Execution $id $expected"
}
function Await-Message([string]$id, [string]$expected) {
    Until { (Get "/v1/messages/$id").status -eq $expected } "Message $id $expected"
}
function Await-Submitted([string]$chatId, [string]$executionId) {
    try {
        Until { $null -ne (Get-AgentMessage $chatId $executionId) } "Agent message created for $executionId"
    } catch {
        $raw = Get "/v1/agent-chats/$chatId/messages"
        $execution = Get "/v1/executions/$executionId"
        Write-Host ("AGENT_MESSAGE_DIAGNOSTIC=" + ($raw | ConvertTo-Json -Compress -Depth 3))
        Write-Host ("AGENT_EXECUTION_DIAGNOSTIC=" + ($execution | ConvertTo-Json -Compress -Depth 3))
        throw
    }
    Get-AgentMessage $chatId $executionId
}

New-Item -ItemType Directory -Path $temp -Force | Out-Null
try {
    if (Get-NetTCPConnection -LocalPort 5397 -State Listen -ErrorAction SilentlyContinue) {
        throw 'Port 5397 is in use; do not disturb an existing listener.'
    }
    Assert (Test-Path -LiteralPath $hostDll) 'Agent API Release build is required before this test.'
    $verifiedOutput = Join-Path $temp 'verified-agent'
    dotnet build (Join-Path $root 'src\Mezhs.Agent.Api\Mezhs.Agent.Api.csproj') -c Release --nologo -v quiet `
        -o $verifiedOutput -p:MezhsAdmissionProbe=true
    if ($LASTEXITCODE -ne 0) { throw 'Verified Agent API build failed.' }
    $hostDll = Join-Path $verifiedOutput 'Mezhs.Agent.Api.dll'

    # Core and Agent YAML are in distinct roots to check independent resolution.
    $coreFolder = Join-Path $temp 'core-config'
    $agentFolder = Join-Path $temp 'agent-config'
    New-Item -ItemType Directory -Path $coreFolder, $agentFolder -Force | Out-Null
    $portableTemp = $temp.Replace('\', '/')
    @"
server:
  listen: $baseUrl
transport:
  electronDirectory: ../../electron
storage:
  root: data/core
connections:
  - id: cap
    name: Capacity Probe
    integration: admission-probe
    workspace: $portableTemp
    limits:
      maxParallel: 1
      minInterval: 0
  - id: spacing
    name: Spacing Probe
    integration: admission-probe
    workspace: $portableTemp
    limits:
      maxParallel: 0
      minInterval: 5000
  - id: retry
    name: Submitted Reply Probe
    integration: model-retry-probe
    workspace: $portableTemp
"@ | Set-Content -LiteralPath (Join-Path $coreFolder 'mezhs.yaml') -Encoding UTF8

    $agentSource = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'mezhs.agent.test.yaml') -Raw
    $header = [regex]::Split($agentSource, '(?m)^policies:\s*$')[0]
    $header = $header.Replace('http://127.0.0.1:5199', $baseUrl)
    $header = $header.Replace('data-agent-test/agent.sqlite', 'data/agent.sqlite')
    $policies = @'
policies:
  capacity:
    connectionId: cap
    instructions: Complete the deterministic capacity test.
    commands:
      allow: []
    environment:
      allow: []
    completion:
      requireDone: false
      requiredSuccessfulCommands: []
    limits:
      commandTimeoutSeconds: 2
  spacing:
    connectionId: spacing
    instructions: Complete the deterministic spacing test.
    commands:
      allow: []
    environment:
      allow: []
    completion:
      requireDone: false
      requiredSuccessfulCommands: []
    limits:
      commandTimeoutSeconds: 2
  retry:
    connectionId: retry
    instructions: Recover the submitted model reply.
    commands:
      allow: [SH, ATTACH]
    environment:
      allow: []
    completion:
      requireDone: true
      requiredSuccessfulCommands: []
    limits:
      commandTimeoutSeconds: 10
'@
    ($header + $policies) | Set-Content -LiteralPath (Join-Path $agentFolder 'agent.yaml') -Encoding UTF8
    $stdout = Join-Path $temp 'agent.stdout.log'
    $stderr = Join-Path $temp 'agent.stderr.log'
    $agent = Start-Process -FilePath dotnet -ArgumentList @($hostDll, '--config', (Join-Path $agentFolder 'agent.yaml'), '--mezhs-config', (Join-Path $coreFolder 'mezhs.yaml')) -WorkingDirectory $root -RedirectStandardOutput $stdout -RedirectStandardError $stderr -WindowStyle Hidden -PassThru
    try {
        Until { try { (Get '/health').status -eq 'ok' } catch { $false } } 'isolated Agent API health' 20
    } catch {
        $details = if (Test-Path $stderr) { Get-Content $stderr -Raw } else { '' }
        throw "Agent probe host failed startup: $details"
    }

    # An ordinary chat uses the SAME integration instance as an Agent model turn.
    $ordinary = Post '/v1/messages' @{ connectionId = 'cap'; content = 'ordinary capacity holder' }
    Until { Test-Path (ProbeFile 'cap' $ordinary.messageId 'started') } 'ordinary capacity admission'
    Assert ((Get "/v1/messages/$($ordinary.messageId)").activity -eq 'waiting') 'Probe provider must report waiting independently of admission.'

    $agentOne = Post '/v1/executions' @{ policyId = 'capacity'; input = 'capacity overlap' }
    Until { (Get "/v1/executions/$($agentOne.executionId)").chatId } 'first Agent chat association'
    $chatOne = (Get "/v1/executions/$($agentOne.executionId)").chatId
    $agentMessage = Await-Submitted $chatOne $agentOne.executionId
    Await-Projection $chatOne 'Waiting'
    $capacityWait = Get "/v1/agent-chats/$chatOne"
    Assert ($capacityWait.admissionWaitReason -eq 'Capacity' -and $capacityWait.admissionMaxParallel -eq 1) 'Capacity blocked status must report the actual maxParallel, not a provider wait.'
    Assert ((Get "/v1/executions/$($agentOne.executionId)").status -eq 'Running') 'Persisted root must stay Running while effective status is Waiting.'
    Assert ((Get "/v1/messages/$($agentMessage.messageId)").status -eq 'Running') 'Waiting must relate to an active Agent model message.'
    Assert ((Get "/v1/messages/$($agentMessage.messageId)").activity -ne 'waiting') 'Capacity Waiting must not depend on provider activity.'

    # Same-chat unrelated ordinary message is queued behind this Agent message.
    $unrelated = Post '/v1/messages' @{ connectionId = 'cap'; chatId = $chatOne; content = 'unrelated same-chat message' }
    Await-Message $unrelated.messageId 'Queued'
    Release 'cap' $ordinary.messageId
    Await-Message $ordinary.messageId 'Completed'
    Until { Test-Path (ProbeFile 'cap' $agentMessage.messageId 'started') } 'Agent admission after capacity release'
    Await-Projection $chatOne 'Running'
    Assert ((Get "/v1/messages/$($agentMessage.messageId)").activity -eq 'waiting') 'Provider waiting must remain available as message detail despite Agent Running.'
    Assert ((Get "/v1/messages/$($unrelated.messageId)").status -eq 'Queued') 'Unrelated message bypassed per-chat ordering.'
    Release 'cap' $agentMessage.messageId
    Await-Execution $agentOne.executionId 'Completed'
    Await-Projection $chatOne 'Completed'

    Until { Test-Path (ProbeFile 'cap' $unrelated.messageId 'started') } 'unrelated provider admission'
    Assert ((Get "/v1/messages/$($unrelated.messageId)").activity -eq 'waiting') 'Unrelated provider activity missing.'
    # New Agent root is Running; its own message is merely queued behind that ordinary provider turn.
    $agentTwo = Post '/v1/executions' @{ policyId = 'capacity'; input = 'same chat isolation'; chatId = $chatOne }
    Until { (Get "/v1/executions/$($agentTwo.executionId)").status -eq 'Running' } 'next root running'
    Until {
        $latest = Get-AgentMessage $chatOne $agentTwo.executionId
        $null -ne $latest
    } 'second Agent message queued'
    $secondMessage = Get-AgentMessage $chatOne $agentTwo.executionId
    Assert ((Get "/v1/messages/$($secondMessage.messageId)").status -eq 'Queued') 'Second Agent model should queue behind unrelated same-chat provider.'
    Await-Projection $chatOne 'Running'
    $null = Post "/v1/executions/$($agentTwo.executionId)/cancel" @{}
    Await-Execution $agentTwo.executionId 'Cancelled'
    Await-Projection $chatOne 'Cancelled'
    Release 'cap' $unrelated.messageId
    Await-Message $unrelated.messageId 'Completed'
    Assert ((Projection $chatOne) -eq 'Cancelled') 'Unrelated provider completion changed cancelled Agent status.'

    # Cancellation during genuine capacity Waiting clears the transient flag.
    $other = Post '/v1/messages' @{ connectionId = 'cap'; content = 'second capacity holder' }
    Until { Test-Path (ProbeFile 'cap' $other.messageId 'started') } 'second capacity holder start'
    $cancelled = Post '/v1/executions' @{ policyId = 'capacity'; input = 'cancel blocked model' }
    Until { (Get "/v1/executions/$($cancelled.executionId)").chatId } 'cancel Agent chat association'
    $cancelChat = (Get "/v1/executions/$($cancelled.executionId)").chatId
    Await-Projection $cancelChat 'Waiting'
    $null = Post "/v1/executions/$($cancelled.executionId)/cancel" @{}
    Await-Execution $cancelled.executionId 'Cancelled'
    Await-Projection $cancelChat 'Cancelled'
    Release 'cap' $other.messageId
    Await-Message $other.messageId 'Completed'
    Assert ((Projection $cancelChat) -eq 'Cancelled') 'Cancelled Agent retained stale capacity Waiting.'

    # A provider failure after admission must end the root without retaining Waiting.
    $failureHolder = Post '/v1/messages' @{ connectionId = 'cap'; content = 'provider failure holder' }
    Until { Test-Path (ProbeFile 'cap' $failureHolder.messageId 'started') } 'provider failure holder admission'
    $failureAgent = Post '/v1/executions' @{ policyId = 'capacity'; input = 'simulate provider failure' }
    Until { (Get "/v1/executions/$($failureAgent.executionId)").chatId } 'failure Agent chat association'
    $failureChat = (Get "/v1/executions/$($failureAgent.executionId)").chatId
    $failureMessage = Await-Submitted $failureChat $failureAgent.executionId
    Await-Projection $failureChat 'Waiting'
    Release 'cap' $failureHolder.messageId
    Await-Message $failureHolder.messageId 'Completed'
    Until { Test-Path (ProbeFile 'cap' $failureMessage.messageId 'started') } 'failing Agent provider admission'
    Await-Projection $failureChat 'Running'
    [IO.File]::WriteAllText((ProbeFile 'cap' $failureMessage.messageId 'fail'), 'fail')
    Await-Message $failureMessage.messageId 'Failed'
    Await-Execution $failureAgent.executionId 'Failed'
    Await-Projection $failureChat 'Failed'

    # Unlimited parallel capacity still reports positive configured start spacing.
    $spacingFirst = Post '/v1/messages' @{ connectionId = 'spacing'; content = 'spacing first' }
    Until { Test-Path (ProbeFile 'spacing' $spacingFirst.messageId 'started') } 'spacing first start'
    Release 'spacing' $spacingFirst.messageId
    Await-Message $spacingFirst.messageId 'Completed'
    $spacingAgent = Post '/v1/executions' @{ policyId = 'spacing'; input = 'spacing blocked Agent' }
    Until { (Get "/v1/executions/$($spacingAgent.executionId)").chatId } 'spacing Agent chat'
    $spacingChat = (Get "/v1/executions/$($spacingAgent.executionId)").chatId
    Await-Projection $spacingChat 'Waiting'
    $spacingWait = Get "/v1/agent-chats/$spacingChat"
    Assert ($spacingWait.admissionWaitReason -eq 'Spacing' -and $null -eq $spacingWait.admissionMaxParallel) 'Start-spacing throttling must not claim capacity is exhausted.'
    Assert ((Get "/v1/executions/$($spacingAgent.executionId)").status -eq 'Running') 'Spacing Waiting was incorrectly persisted.'
    $spacingMessage = Await-Submitted $spacingChat $spacingAgent.executionId
    Until { Test-Path (ProbeFile 'spacing' $spacingMessage.messageId 'started') } 'spacing admission after interval' 12
    Await-Projection $spacingChat 'Running'
    Assert ((Get "/v1/messages/$($spacingMessage.messageId)").activity -eq 'waiting') 'Provider waiting after spacing admission must not keep Waiting.'
    Release 'spacing' $spacingMessage.messageId
    Await-Execution $spacingAgent.executionId 'Completed'
    Await-Projection $spacingChat 'Completed'

    foreach ($inputText in @('new retry fixture', 'legacy retry fixture', 'partial reply fixture', 'restart successor fixture', 'cancel retry fixture')) {
        $execution = Post '/v1/executions' @{ policyId = 'retry'; input = $inputText }
        Await-Execution $execution.executionId 'Failed'
        $failedExecution = Get "/v1/executions/$($execution.executionId)"
        $chatId = $failedExecution.chatId
        $prefix = Join-Path $temp "retry-$chatId"
        $snapshot = Get "/v1/agent-chats/$chatId/messages"
        $before = @(foreach ($message in $snapshot) { $message })
        $failed = $before[-1]
        Assert ($failed.status -eq 'Failed' -and $failed.origin -eq 'command-result' -and $failed.fileIds.Count -eq 1) "Failed model continuation or file missing: $($failedExecution.error)"
        $runtime = Get "/v1/agent-chats/$chatId/runtime"
        Assert ($runtime.retry.messageId -eq $failed.messageId -and $runtime.retry.executionId -eq $execution.executionId) "Retry target mismatch for $inputText. Expected $($execution.executionId)/$($failed.messageId), got $($runtime.retry | ConvertTo-Json -Compress). Execution error: $(($failedExecution.error -split '\r?\n')[0]). Message error: $(($failed.error -split '\r?\n')[0])."
        $route = "/v1/executions/$($execution.executionId)/messages/$($failed.messageId)/retry"
        $stale = Invoke-WebRequest -Method Post -Uri "$baseUrl/v1/executions/$($execution.executionId)/messages/$($before[0].messageId)/retry" -SkipHttpErrorCheck
        Assert ($stale.StatusCode -eq 400) 'Retry accepted an earlier request in the same execution.'
        if ($inputText -eq 'new retry fixture') {
            $null = Invoke-RestMethod -Method Patch -Uri "$baseUrl/v1/agent-chats/$chatId" -ContentType 'application/json' -Body '{"paused":true}'
            $pausedRetry = Invoke-WebRequest -Method Post -Uri "$baseUrl$route" -SkipHttpErrorCheck
            Assert ($pausedRetry.StatusCode -eq 400 -and $null -eq (Get "/v1/agent-chats/$chatId/runtime").retry) 'Retry was available in a paused chat.'
            $null = Invoke-RestMethod -Method Patch -Uri "$baseUrl/v1/agent-chats/$chatId" -ContentType 'application/json' -Body '{"paused":false}'
        }
        if ($inputText -ne 'legacy retry fixture') {
            Until { Test-Path -LiteralPath "$prefix.cleanup" } 'prior Agent worker cleanup'
        }
        $accepted = Invoke-WebRequest -Method Post -Uri "$baseUrl$route"
        Assert ($accepted.StatusCode -eq 202) 'Agent retry was not accepted.'
        $duplicate = Invoke-WebRequest -Method Post -Uri "$baseUrl$route" -SkipHttpErrorCheck
        Assert ($duplicate.StatusCode -eq 400) 'Duplicate model retry was accepted.'
        if ($inputText -ne 'legacy retry fixture') {
            Assert ((Get "/v1/executions/$($execution.executionId)").status -eq 'Queued' -and
                !(Test-Path -LiteralPath "$prefix.reads")) 'Retry started before the earlier worker finished cleanup.'
            if ($inputText -eq 'new retry fixture') {
                $laterRoot = Post '/v1/executions' @{ policyId = 'retry'; input = 'queued follow-up'; chatId = $chatId }
                Start-Sleep -Milliseconds 250
                Assert ((Get "/v1/executions/$($laterRoot.executionId)").status -eq 'Queued' -and
                    @(Get-Content -LiteralPath "$prefix.submissions").Count -eq 2) 'A newer same-chat execution overtook the accepted retry.'
                $null = Post "/v1/executions/$($laterRoot.executionId)/cancel" @{}
                # The newer root is historical even after cancellation. Complete the queued retry in this case.
                [IO.File]::WriteAllText("$prefix.ready", '')
            }
            [IO.File]::WriteAllText("$prefix.release-cleanup", '')
        }
        Until { Test-Path -LiteralPath "$prefix.reads" } 'provider reply lookup started'

        if ($inputText -eq 'cancel retry fixture') {
            $null = Post "/v1/executions/$($execution.executionId)/cancel" @{}
            Await-Execution $execution.executionId 'Cancelled'
            Assert (!(Test-Path -LiteralPath "$prefix.stops") -and (Get "/v1/messages/$($failed.messageId)").status -eq 'Failed') 'Cancelling lookup attempted to stop or change the submitted provider turn.'
            continue
        }
        if ($inputText -eq 'new retry fixture') {
            Await-Execution $execution.executionId 'Completed'
            Assert ((Get "/v1/messages/$($failed.messageId)").status -eq 'Completed' -and
                @(Get-Content -LiteralPath "$prefix.submissions").Count -eq 2 -and
                @(Get-Content -LiteralPath "$prefix.shell").Count -eq 1) 'The accepted retry did not finish in the original queue position.'
            continue
        }

        [IO.File]::WriteAllText("$prefix.unavailable", '')
        Await-Execution $execution.executionId 'Failed'
        $runtime = Get "/v1/agent-chats/$chatId/runtime"
        Assert ($runtime.retry.messageId -eq $failed.messageId -and $runtime.retry.error -like '*still has no completed reply*') 'An incomplete reply lost Retry or its feedback.'
        Assert ((Get "/v1/messages/$($failed.messageId)").status -eq 'Failed') 'Incomplete lookup changed the failed message.'

        $successor = $inputText -eq 'restart successor fixture'
        $storedOutput = if ($inputText -eq 'partial reply fixture' -or $successor) {
            Invoke-RestMethod -Method Post -Uri "$baseUrl/v1/files" -Form @{
                connectionId = 'retry'; file = (Get-Item -LiteralPath "$prefix.input")
            }
        }
        $null = Invoke-WebRequest -Method Post -Uri "$baseUrl$route"
        if ($inputText -ne 'new retry fixture') {
            Until { @(Get-Content -LiteralPath "$prefix.reads").Count -eq 2 } 'second lookup before restart'
            Stop-Process -Id $agent.Id -Force
            Assert ($agent.WaitForExit(5000)) 'Isolated Agent API did not stop for restart.'
            if ($storedOutput) {
                # Seed the durable Core records just before the Agent store acknowledges the handoff.
                $seedReply = @'
import json, sqlite3, sys
from datetime import datetime, timedelta
db, previous, request, output, created, successor = sys.argv[1:]
created = datetime.fromisoformat(created)
with sqlite3.connect(db) as connection:
    def read(message_id):
        return json.loads(connection.execute("SELECT Json FROM Messages WHERE MessageId=?", (message_id,)).fetchone()[0])

    def insert(message, offset):
        at = (created + timedelta(milliseconds=offset)).isoformat()
        message.update(createdAt=at, completedAt=at)
        connection.execute("INSERT INTO Messages (MessageId,ChatId,ConnectionId,CreatedAt,Json) VALUES (?,?,?,?,?)",
                           (message["messageId"], message["chatId"], message["connectionId"], at, json.dumps(message)))

    reply = read(previous)
    reply.update(messageId=request + "-reply", parentMessageId=request,
                 content="Recovered model reply.\n<DONE>", fileIds=[output])
    if successor == "True":
        original = read(request)
        original.update(status=reply["status"], replyMessageId=reply["messageId"], error=None)
        connection.execute("UPDATE Messages SET Json=? WHERE MessageId=?", (json.dumps(original), request))
        insert({**reply, "content": "Follow-up is needed.", "fileIds": []}, 0)
        next_request = {**original, "messageId": request + "-next", "origin": "agent-runtime",
                        "replyMessageId": request + "-next-reply", "recoveryConversationId": None,
                        "resumedFromMessageId": request, "fileIds": []}
        insert(next_request, 1)
        insert({**reply, "messageId": request + "-next-reply", "parentMessageId": request + "-next"}, 2)
    else:
        insert(reply, 0)
'@
                python -c $seedReply (Join-Path $coreFolder 'data\core\chats.sqlite') $before[-2].messageId $failed.messageId $storedOutput.fileId ([DateTimeOffset]::UtcNow.ToString('O')) $successor.ToString()
                Assert ($LASTEXITCODE -eq 0) 'Could not persist the partial reply fixture.'
            }
            $agent = Start-Process -FilePath dotnet -ArgumentList @($hostDll, '--config', (Join-Path $agentFolder 'agent.yaml'), '--mezhs-config', (Join-Path $coreFolder 'mezhs.yaml')) -WorkingDirectory $root -RedirectStandardOutput $stdout -RedirectStandardError $stderr -WindowStyle Hidden -PassThru
            Until { try { (Get '/health').status -eq 'ok' } catch { $false } } 'restarted Agent API health' 20
            if (!$storedOutput) {
                Until { @(Get-Content -LiteralPath "$prefix.reads").Count -eq 3 } 'retry lookup resumed after restart'
            }
        }
        if (!$storedOutput) { [IO.File]::WriteAllText("$prefix.ready", '') }
        Await-Execution $execution.executionId 'Completed'
        $snapshot = Get "/v1/agent-chats/$chatId/messages"
        $after = @(foreach ($message in $snapshot) { $message })
        $expectedNewRecords = if ($successor) { 3 } else { 1 }
        Assert ($after.Count -eq ($before.Count + $expectedNewRecords)) 'Recovery created an extra outgoing message.'
        $original = $after | Where-Object { $_.messageId -eq $failed.messageId }
        $reply = $after[-1]
        Assert ($original.messageId -eq $failed.messageId -and $original.status -eq 'Completed' -and $original.fileIds[0] -eq $failed.fileIds[0]) 'Recovery did not preserve the original message and its attachment.'
        $replyParent = if ($successor) { "$($failed.messageId)-next" } else { $failed.messageId }
        Assert ($reply.parentMessageId -eq $replyParent -and $reply.fileIds.Count -eq 1) 'Recovered reply is missing its original request link or output file.'
        if ($storedOutput) {
            Assert ($reply.fileIds[0] -eq $storedOutput.fileId -and @(Get-Content -LiteralPath "$prefix.reads").Count -eq 2) 'Restart re-read the provider or replaced a persisted output attachment.'
        }
        Assert ((@(Get-Content -LiteralPath "$prefix.submissions")).Count -eq 2) 'The provider was sent the original continuation again.'
        Assert ((@(Get-Content -LiteralPath "$prefix.shell")).Count -eq 1) 'The original shell command executed again.'
        Assert (((Get-Content -LiteralPath "$prefix.input-ids") -join ',') -eq $failed.fileIds[0]) 'The original provider input used an unexpected attachment.'
        Assert ($null -eq (Get "/v1/agent-chats/$chatId/runtime").retry) 'Retry remained available after recovering the reply.'
    }

    Assert (Test-Path (Join-Path $coreFolder 'data\core\chats.sqlite')) 'Core storage did not resolve relative to Core YAML.'
    Assert (Test-Path (Join-Path $agentFolder 'data\agent.sqlite')) 'Agent storage did not resolve relative to Agent YAML.'
    Write-Host 'PASS: real Agent API admission reason and capacity, ordinary/Agent shared slots, provider waiting remains Running after admission, list/detail parity, cancellation, terminal cleanup, spacing and separately rooted config.'
    Write-Host 'PASS: submitted Agent reply recovery, legacy eligibility, duplicate protection, preserved shell and attachments, and read-only retry.'
} finally {
    if ($null -ne $agent -and -not $agent.HasExited) {
        Stop-Process -Id $agent.Id -Force -ErrorAction SilentlyContinue
        $agent.WaitForExit(5000) | Out-Null
    }
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
