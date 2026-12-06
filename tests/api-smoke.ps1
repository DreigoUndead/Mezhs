$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http

$projectRoot = Split-Path -Parent $PSScriptRoot
$configPath = Join-Path $PSScriptRoot 'mezhs.test.yaml'
$dataPath = Join-Path $PSScriptRoot 'data'
$stdoutPath = Join-Path $PSScriptRoot 'api-smoke.out.log'
$stderrPath = Join-Path $PSScriptRoot 'api-smoke.err.log'

function Assert-ApiError {
    param(
        [Parameter(Mandatory = $true)][string]$Method,
        [Parameter(Mandatory = $true)][string]$Uri,
        [string]$Body,
        [Parameter(Mandatory = $true)][int]$ExpectedStatus,
        [Parameter(Mandatory = $true)][string]$ExpectedError
    )

    $client = [Net.Http.HttpClient]::new()
    $request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::new($Method), $Uri)
    $response = $null
    try {
        if ($null -ne $Body) {
            $request.Content = [Net.Http.StringContent]::new($Body, [Text.Encoding]::UTF8, 'application/json')
        }
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        $responseBody = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        if ([int]$response.StatusCode -ne $ExpectedStatus) {
            throw "Expected HTTP $ExpectedStatus from $Method $Uri, got $([int]$response.StatusCode): $responseBody"
        }
        $payload = $responseBody | ConvertFrom-Json
        if ([string]$payload.error -notlike "*$ExpectedError*") {
            throw "Expected JSON error containing '$ExpectedError', got: $responseBody"
        }
    }
    finally {
        if ($null -ne $response) { $response.Dispose() }
        $request.Dispose()
        $client.Dispose()
    }
}

# Some launch environments expose both Path and PATH. Windows PowerShell's
# Start-Process rejects that duplicate, so normalize it before spawning dotnet.
$processPath = $env:Path
Remove-Item Env:PATH -ErrorAction SilentlyContinue
$env:Path = $processPath

if (Test-Path -LiteralPath $dataPath) {
    Remove-Item -LiteralPath $dataPath -Recurse -Force
}
foreach ($path in @($stdoutPath, $stderrPath)) {
    if (Test-Path -LiteralPath $path) {
        Remove-Item -LiteralPath $path -Force
    }
}

$process = Start-Process -FilePath 'dotnet' `
    -ArgumentList @('run', '--project', (Join-Path $projectRoot 'src\Mezhs.Api\Mezhs.Api.csproj'), '-c', 'Release', '--no-build', '--', '--config', $configPath) `
    -WorkingDirectory $projectRoot `
    -RedirectStandardOutput $stdoutPath `
    -RedirectStandardError $stderrPath `
    -WindowStyle Hidden `
    -PassThru

try {
    $baseUrl = 'http://127.0.0.1:5198'
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(20)
    do {
        try {
            $health = Invoke-RestMethod -Uri "$baseUrl/health"
            break
        }
        catch {
            if ([DateTimeOffset]::UtcNow -ge $deadline) { throw }
            Start-Sleep -Milliseconds 200
        }
    } while ($true)

    if ($health.status -ne 'ok') { throw 'Health endpoint failed.' }

    $connections = Invoke-RestMethod -Uri "$baseUrl/v1/connections"
    $plainConnection = $connections | Where-Object { $_.id -eq 'test' }
    $loginConnection = $connections | Where-Object { $_.id -eq 'test-login' }
    if ($plainConnection.requiresLogin) { throw 'Login capability was advertised without a login module.' }
    if (-not $loginConnection.requiresLogin) { throw 'Login module was not advertised by connection metadata.' }
    if ($plainConnection.integration -ne 'mock' -or $loginConnection.integration -ne 'mock-login') {
        throw 'Connection integration metadata was invalid.'
    }
    if ($null -ne $plainConnection.integrationName) {
        throw 'Connection metadata still exposes redundant integrationName.'
    }
    if ($null -ne $plainConnection.supportsModels -or -not $plainConnection.allowFiles -or $plainConnection.defaultModel -ne 'mock-fast') {
        throw 'Connection model metadata was invalid.'
    }
    $models = Invoke-RestMethod -Uri "$baseUrl/v1/connections/test/models"
    if ($models.Count -ne 3 -or $models[0].id -ne 'default' -or $models[0].name -ne 'Default') {
        throw 'Model endpoint did not prepend the provider-default option.'
    }
    if ((@($models[1].id, $models[2].id) -join ',') -ne 'mock-fast,mock-deep') {
        throw 'Model endpoint did not return discovered integration models.'
    }
    $login = Invoke-RestMethod -Method Post -Uri "$baseUrl/v1/connections/test-login/login"
    if ($login.status -ne 'ready') { throw 'Login module endpoint did not complete.' }

    $category = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/categories" `
        -ContentType 'application/json' `
        -Body '{"name":"Research"}'
    if (-not $category.categoryId) { throw 'Category creation did not return an identifier.' }

    Assert-ApiError `
        -Method 'POST' `
        -Uri "$baseUrl/v1/categories" `
        -Body '{"name":"Research"}' `
        -ExpectedStatus 400 `
        -ExpectedError 'already exists'
    Assert-ApiError `
        -Method 'DELETE' `
        -Uri "$baseUrl/v1/chats/not-a-chat" `
        -ExpectedStatus 404 `
        -ExpectedError 'not-a-chat'

    $created = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/messages" `
        -ContentType 'application/json' `
        -Body (ConvertTo-Json @{
            connectionId = 'test'
            categoryId = $category.categoryId
            content = 'hello'
            model = 'mock-fast'
        })

    if (-not $created.messageId -or -not $created.chatId) {
        throw 'Message creation did not return identifiers.'
    }
    if ($created.model -ne 'mock-fast') {
        throw 'Explicit model was not accepted on message creation.'
    }

    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(10)
    do {
        $completed = Invoke-RestMethod -Uri "$baseUrl/v1/messages/$($created.messageId)"
        if ($completed.status -eq 'Completed') { break }
        if ($completed.status -eq 'Failed') { throw $completed.error }
        if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'Message polling timed out.' }
        Start-Sleep -Milliseconds 50
    } while ($true)

    if ($completed.reply.content -ne 'Echo: hello') { throw 'Unexpected reply.' }
    if ($completed.model -ne 'mock-fast' -or $completed.reply.model -ne 'mock-served') {
        throw 'Requested and provider-served models were not persisted separately.'
    }

    # Backward-compatible follow-up: an existing chat may omit connectionId and
    # continues through the connection used by its latest message.
    $implicitFollowUp = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/messages" `
        -ContentType 'application/json' `
        -Body (ConvertTo-Json @{
            chatId = $created.chatId
            content = 'implicit same connection'
            model = 'mock-deep'
        })

    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(10)
    do {
        $implicitCompleted = Invoke-RestMethod -Uri "$baseUrl/v1/messages/$($implicitFollowUp.messageId)"
        if ($implicitCompleted.status -eq 'Completed') { break }
        if ($implicitCompleted.status -eq 'Failed') { throw $implicitCompleted.error }
        if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'Implicit follow-up polling timed out.' }
        Start-Sleep -Milliseconds 50
    } while ($true)
    if ($implicitCompleted.connectionId -ne 'test' -or $implicitCompleted.reply.connectionId -ne 'test') {
        throw 'Existing chat did not inherit its latest connection when connectionId was omitted.'
    }
    if ($implicitCompleted.model -ne 'mock-deep' -or $implicitCompleted.reply.model -ne 'mock-served') {
        throw 'Per-message requested model was confused with the provider-served reply model.'
    }

    $uploadPath = Join-Path $PSScriptRoot 'attachment-smoke.txt'
    [IO.File]::WriteAllText($uploadPath, 'MEZHS-ATTACHMENT-SMOKE', [Text.Encoding]::UTF8)
    $http = [Net.Http.HttpClient]::new()
    try {
        $multipart = [Net.Http.MultipartFormDataContent]::new()
        $multipart.Add([Net.Http.StringContent]::new('test'), 'connectionId')
        $fileStream = [IO.File]::OpenRead($uploadPath)
        $fileContent = [Net.Http.StreamContent]::new($fileStream)
        $fileContent.Headers.ContentType = [Net.Http.Headers.MediaTypeHeaderValue]::Parse('text/plain')
        $multipart.Add($fileContent, 'file', 'attachment-smoke.txt')
        $uploadResponse = $http.PostAsync("$baseUrl/v1/files", $multipart).GetAwaiter().GetResult()
        $uploadBody = $uploadResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        if (-not $uploadResponse.IsSuccessStatusCode) { throw "File upload failed: $uploadBody" }
        $uploaded = $uploadBody | ConvertFrom-Json
    }
    finally {
        if ($null -ne $multipart) { $multipart.Dispose() }
        if ($null -ne $fileStream) { $fileStream.Dispose() }
        $http.Dispose()
    }

    if (-not $uploaded.fileId -or $uploaded.name -ne 'attachment-smoke.txt') {
        throw 'File upload metadata was invalid.'
    }
    $downloaded = (Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl$($uploaded.contentUrl)").Content
    if ($downloaded -notlike '*MEZHS-ATTACHMENT-SMOKE*') { throw 'Downloaded file content did not match.' }
    $downloadResponse = Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl$($uploaded.downloadUrl)"
    if ($downloadResponse.Content -notlike '*MEZHS-ATTACHMENT-SMOKE*') {
        throw 'Attachment download content did not match.'
    }
    $contentDisposition = [string]$downloadResponse.Headers['Content-Disposition']
    if ($contentDisposition -notmatch 'attachment' -or $contentDisposition -notmatch 'attachment-smoke\.txt') {
        throw "Attachment download filename was invalid: $contentDisposition"
    }

    $attachmentMessage = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/messages" `
        -ContentType 'application/json' `
        -Body (ConvertTo-Json @{
            connectionId = 'test'
            content = 'read the attachment'
            fileIds = @($uploaded.fileId)
        })

    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(10)
    do {
        $attachmentCompleted = Invoke-RestMethod -Uri "$baseUrl/v1/messages/$($attachmentMessage.messageId)"
        if ($attachmentCompleted.status -eq 'Completed') { break }
        if ($attachmentCompleted.status -eq 'Failed') { throw $attachmentCompleted.error }
        if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'Attachment message polling timed out.' }
        Start-Sleep -Milliseconds 50
    } while ($true)
    if ($attachmentCompleted.reply.parentMessageId -ne $attachmentCompleted.messageId) {
        throw 'Typed reply did not expose its persisted parent message ID.'
    }
    if ($attachmentCompleted.model -ne 'mock-fast' -or $attachmentCompleted.reply.model -ne 'mock-served') {
        throw 'New chat with an omitted requested model did not use the connection defaultModel.'
    }

    $echoedFile = $attachmentCompleted.reply.files | Select-Object -First 1
    if ($echoedFile.name -ne 'echo-attachment-smoke.txt') { throw 'Integration output file was not imported.' }
    $echoedContent = (Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl$($echoedFile.contentUrl)").Content
    if ($echoedContent -notlike '*MEZHS-ATTACHMENT-SMOKE*') { throw 'Integration output file content did not match.' }

    # Same local chat, different connection, reusing a file uploaded through the first connection.
    $second = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/messages" `
        -ContentType 'application/json' `
        -Body (ConvertTo-Json @{
            connectionId = 'test-login'
            chatId = $created.chatId
            content = 'again through the other connection'
            fileIds = @($uploaded.fileId)
        })

    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(10)
    do {
        $secondCompleted = Invoke-RestMethod -Uri "$baseUrl/v1/messages/$($second.messageId)"
        if ($secondCompleted.status -eq 'Completed') { break }
        if ($secondCompleted.status -eq 'Failed') { throw $secondCompleted.error }
        if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'Second message polling timed out.' }
        Start-Sleep -Milliseconds 50
    } while ($true)
    if ($secondCompleted.connectionId -ne 'test-login' -or $secondCompleted.reply.connectionId -ne 'test-login') {
        throw 'Existing chat did not switch to the selected second connection.'
    }
    if (($secondCompleted.reply.files | Select-Object -First 1).name -ne 'echo-attachment-smoke.txt') {
        throw 'A local upload could not be reused through another connection.'
    }

    # Switch the same local chat back to the original connection without a model.
    # The API restores the last requested model used by this chat on that connection.
    $third = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/messages" `
        -ContentType 'application/json' `
        -Body (ConvertTo-Json @{
            connectionId = 'test'
            chatId = $created.chatId
            content = 'back again'
        })

    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(10)
    do {
        $thirdCompleted = Invoke-RestMethod -Uri "$baseUrl/v1/messages/$($third.messageId)"
        if ($thirdCompleted.status -eq 'Completed') { break }
        if ($thirdCompleted.status -eq 'Failed') { throw $thirdCompleted.error }
        if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'Third message polling timed out.' }
        Start-Sleep -Milliseconds 50
    } while ($true)
    if ($thirdCompleted.connectionId -ne 'test' -or $thirdCompleted.reply.connectionId -ne 'test') {
        throw 'Existing chat did not switch back to the original connection.'
    }
    if ($thirdCompleted.model -ne 'mock-deep' -or $thirdCompleted.reply.model -ne 'mock-served') {
        throw 'Existing chat did not restore the saved model for the selected connection.'
    }

    # A present but empty model explicitly resets the chat/connection to provider Default.
    $resetDefault = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/messages" `
        -ContentType 'application/json' `
        -Body (ConvertTo-Json @{
            connectionId = 'test'
            chatId = $created.chatId
            content = 'reset to default'
            model = ''
        })

    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(10)
    do {
        $resetCompleted = Invoke-RestMethod -Uri "$baseUrl/v1/messages/$($resetDefault.messageId)"
        if ($resetCompleted.status -eq 'Completed') { break }
        if ($resetCompleted.status -eq 'Failed') { throw $resetCompleted.error }
        if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'Default reset polling timed out.' }
        Start-Sleep -Milliseconds 50
    } while ($true)
    if ($null -ne $resetCompleted.model) {
        throw 'Explicit empty model did not reset the saved model to provider Default.'
    }

    # Once Default is the latest saved selection, omission inherits Default as well.
    $afterReset = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/messages" `
        -ContentType 'application/json' `
        -Body (ConvertTo-Json @{
            connectionId = 'test'
            chatId = $created.chatId
            content = 'default again'
        })

    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(10)
    do {
        $afterResetCompleted = Invoke-RestMethod -Uri "$baseUrl/v1/messages/$($afterReset.messageId)"
        if ($afterResetCompleted.status -eq 'Completed') { break }
        if ($afterResetCompleted.status -eq 'Failed') { throw $afterResetCompleted.error }
        if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'Inherited Default polling timed out.' }
        Start-Sleep -Milliseconds 50
    } while ($true)
    if ($null -ne $afterResetCompleted.model) {
        throw 'Omitted model did not inherit the saved provider Default selection.'
    }

    $chatList = Invoke-RestMethod -Uri "$baseUrl/v1/chats"
    $listedChat = $chatList | Where-Object { $_.chatId -eq $created.chatId }
    if ($listedChat.categoryId -ne $category.categoryId) {
        throw 'Global chat list did not preserve category assignment.'
    }

    $renamed = Invoke-RestMethod -Method Patch -Uri "$baseUrl/v1/chats/$($created.chatId)" `
        -ContentType 'application/json' -Body '{"title":"  Renamed agent  "}'
    if ($renamed.title -ne 'Renamed agent' -or $renamed.categoryId -ne $category.categoryId) {
        throw 'Renaming did not preserve the trimmed title and the existing category.'
    }
    $renamedChat = Invoke-RestMethod -Uri "$baseUrl/v1/chats/$($created.chatId)"
    if ($renamedChat.title -ne 'Renamed agent') {
        throw 'Renamed title did not appear on chat retrieval.'
    }
    # SQLite is now the Core ChatStore source of truth. Inspect the persisted
    # record rather than the retained (read-only) legacy chat.json layout.
    $chatDatabase = Join-Path $dataPath 'chats.sqlite'
    $storedChatJson = python -c "import sqlite3,sys; print(sqlite3.connect(sys.argv[1]).execute('SELECT Json FROM Chats WHERE ChatId = ?', (sys.argv[2],)).fetchone()[0])" $chatDatabase $created.chatId
    if ($LASTEXITCODE -ne 0) { throw 'Could not query Core ChatStore SQLite database.' }
    $storedChat = $storedChatJson | ConvertFrom-Json
    if ($storedChat.title -ne 'Renamed agent') {
        throw 'Renamed title was not persisted to SQLite.'
    }
    Assert-ApiError -Method 'PATCH' -Uri "$baseUrl/v1/chats/$($created.chatId)" `
        -Body '{"title":" "}' -ExpectedStatus 400 -ExpectedError 'title'

    $history = Invoke-RestMethod -Uri "$baseUrl/v1/chats/$($created.chatId)/messages"
    if ($history.Count -ne 12) { throw "Expected 12 logged messages, got $($history.Count)." }
    $userConnections = @($history | Where-Object { $_.role -eq 'user' } | ForEach-Object { $_.connectionId })
    if (($userConnections -join ',') -ne 'test,test,test-login,test,test,test') {
        throw "Expected user connections test,test,test-login,test,test,test; got $($userConnections -join ',')."
    }
    $userModels = @($history | Where-Object { $_.role -eq 'user' } | ForEach-Object {
        if ($null -eq $_.model) { '' } else { $_.model }
    })
    if (($userModels -join ',') -ne 'mock-fast,mock-deep,,mock-deep,,') {
        throw "Unexpected persisted user models: $($userModels -join ',')."
    }
    $assistantModels = @($history | Where-Object { $_.role -eq 'assistant' } | ForEach-Object { $_.model })
    if (($assistantModels -join ',') -ne 'mock-served,mock-served,mock-served,mock-served,mock-served,mock-served') {
        throw "Unexpected persisted assistant models: $($assistantModels -join ',')."
    }

    foreach ($originalRequest in @($created, $second)) {
        $replay = Invoke-RestMethod -Method Post -Uri "$baseUrl/v1/messages/$($originalRequest.messageId)/replay"
        if ($replay.replayOfMessageId -ne $originalRequest.messageId -or $replay.chatId -ne $originalRequest.chatId -or
            $replay.messageId -eq $originalRequest.messageId) { throw 'Replay linkage failed.' }
        if ($replay.connectionId -ne $originalRequest.connectionId) { throw 'Replay did not retain the original request connection.' }
        if ($replay.model -ne $originalRequest.model) { throw 'Replay did not retain the original request model.' }
        if ($replay.content -ne $originalRequest.content -or
            ($replay.files.fileId -join ',') -ne ($originalRequest.files.fileId -join ',')) {
            throw 'Replay did not retain the original prompt and attachments.'
        }

        $deadline = [DateTimeOffset]::UtcNow.AddSeconds(10)
        do {
            $replayCompleted = Invoke-RestMethod -Uri "$baseUrl/v1/messages/$($replay.messageId)"
            if ($replayCompleted.status -eq 'Completed') { break }
            if ($replayCompleted.status -eq 'Failed') { throw $replayCompleted.error }
            if ([DateTimeOffset]::UtcNow -ge $deadline) { throw 'Replay polling timed out.' }
            Start-Sleep -Milliseconds 50
        } while ($true)
    }

    Invoke-RestMethod `
        -Method Patch `
        -Uri "$baseUrl/v1/chats/$($created.chatId)" `
        -ContentType 'application/json' `
        -Body '{"categoryId":null}' | Out-Null
    Invoke-RestMethod -Method Delete -Uri "$baseUrl/v1/categories/$($category.categoryId)"

    # A shared-group deletion and a chat deletion must serialize their mutations:
    # both DELETEs succeed and the surviving chat is never left in a removed group.
    $raceHttp = [System.Net.Http.HttpClient]::new()
    try {
        for ($raceIndex = 0; $raceIndex -lt 4; $raceIndex++) {
            $raceCategory = Invoke-RestMethod -Method Post -Uri "$baseUrl/v1/categories" `
                -ContentType 'application/json' `
                -Body (ConvertTo-Json @{ name = "deletion-race-$raceIndex-$([Guid]::NewGuid().ToString('N'))" })
            $raceBody = ConvertTo-Json @{ connectionId = 'test'; categoryId = $raceCategory.categoryId }
            $raceDeletedChat = Invoke-RestMethod -Method Post -Uri "$baseUrl/v1/chats" `
                -ContentType 'application/json' -Body $raceBody
            $raceSurvivor = Invoke-RestMethod -Method Post -Uri "$baseUrl/v1/chats" `
                -ContentType 'application/json' -Body $raceBody

            $removeGroup = $raceHttp.DeleteAsync("$baseUrl/v1/categories/$($raceCategory.categoryId)")
            $removeChat = $raceHttp.DeleteAsync("$baseUrl/v1/chats/$($raceDeletedChat.chatId)")
            [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]@($removeGroup, $removeChat))
            $groupResponse = $removeGroup.Result
            $chatResponse = $removeChat.Result
            try {
                if (-not $groupResponse.IsSuccessStatusCode -or -not $chatResponse.IsSuccessStatusCode) {
                    throw "Concurrent group/chat delete failed: group $([int]$groupResponse.StatusCode), chat $([int]$chatResponse.StatusCode)."
                }
            } finally {
                $groupResponse.Dispose()
                $chatResponse.Dispose()
            }

            $afterRace = Invoke-RestMethod -Uri "$baseUrl/v1/chats/$($raceSurvivor.chatId)"
            if ($null -ne $afterRace.categoryId) {
                throw "Concurrent group/chat deletion left a dangling group assignment."
            }
            Invoke-RestMethod -Method Delete -Uri "$baseUrl/v1/chats/$($raceSurvivor.chatId)" | Out-Null
        }
    } finally {
        $raceHttp.Dispose()
    }

    $singleDeleteChat = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/chats" `
        -ContentType 'application/json' `
        -Body '{"connectionId":"test"}'
    Invoke-RestMethod -Method Delete -Uri "$baseUrl/v1/chats/$($singleDeleteChat.chatId)" | Out-Null

    $bulkDeleteChatA = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/chats" `
        -ContentType 'application/json' `
        -Body '{"connectionId":"test"}'
    $bulkDeleteChatB = Invoke-RestMethod `
        -Method Post `
        -Uri "$baseUrl/v1/chats" `
        -ContentType 'application/json' `
        -Body '{"connectionId":"test"}'
    $bulkIds = @($created.chatId, $bulkDeleteChatA.chatId, $bulkDeleteChatB.chatId)
    $bulkDeleteResult = Invoke-RestMethod `
        -Method Delete `
        -Uri "$baseUrl/v1/chats" `
        -ContentType 'application/json' `
        -Body (ConvertTo-Json @{ chatIds = $bulkIds })
    if (@($bulkDeleteResult.deletedChatIds).Count -ne $bulkIds.Count) {
        throw 'Bulk conversation deletion did not report every deleted chat.'
    }

    $remainingChats = @(Invoke-RestMethod -Uri "$baseUrl/v1/chats")
    $deletedIds = @($singleDeleteChat.chatId) + $bulkIds
    if ($remainingChats | Where-Object { $deletedIds -contains $_.chatId }) {
        throw 'Deleted conversations remained in the chat list.'
    }
    foreach ($deletedId in $deletedIds) {
        $remainingRows = python -c "import sqlite3,sys; print(sqlite3.connect(sys.argv[1]).execute('SELECT COUNT(*) FROM Chats WHERE ChatId = ?', (sys.argv[2],)).fetchone()[0])" $chatDatabase $deletedId
        if ($LASTEXITCODE -ne 0 -or [int]$remainingRows -ne 0) {
            throw "Deleted conversation data remained in Core SQLite: $deletedId"
        }
    }
    $fileAfterChatDeletion = (Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl$($uploaded.contentUrl)").Content
    if ($fileAfterChatDeletion -notlike '*MEZHS-ATTACHMENT-SMOKE*') {
        throw 'Deleting a conversation also deleted reusable file storage.'
    }

    Write-Output "PASS message=$($created.messageId) chat=$($created.chatId) history=$($history.Count) implicit-follow-up=ok multi-connection=ok categories=ok files=ok downloads=ok deletion=ok api-errors=ok login=ok models=ok model-restore=ok default-reset=ok"

}
finally {
    if (-not $process.HasExited) {
        Stop-Process -Id $process.Id -Force
    }
    $uploadPath = Join-Path $PSScriptRoot 'attachment-smoke.txt'
    if (Test-Path -LiteralPath $uploadPath) {
        Remove-Item -LiteralPath $uploadPath -Force
    }
}
