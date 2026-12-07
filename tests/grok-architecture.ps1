# Guards Grok ownership boundaries, shared account lifecycle, API model discovery, and native UI send.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot

$forbiddenRoots = @(
    (Join-Path $root 'src\Mezhs.Api'),
    (Join-Path $root 'src\Mezhs.Web'),
    (Join-Path $root 'transports\Mezhs.Browser.Electron'),
    (Join-Path $root 'electron')
)
$forbiddenFiles = $forbiddenRoots |
    ForEach-Object { Get-ChildItem $_ -Recurse -File -ErrorAction SilentlyContinue } |
    Where-Object {
        $_.Extension -in '.cs', '.ts', '.tsx', '.js' -and
        $_.FullName -notmatch '[\\/](node_modules|bin|obj|dist|build)[\\/]'
    }
$matches = @($forbiddenFiles | Select-String -Pattern 'grok|xai' -CaseSensitive:$false)
if ($matches.Count -gt 0) {
    $matches | Select-Object -First 10 | ForEach-Object {
        Write-Error "$($_.Path):$($_.LineNumber): $($_.Line.Trim().Substring(0, [Math]::Min(180, $_.Line.Trim().Length)))"
    }
    throw 'Grok-specific behavior leaked outside the integration boundary.'
}

$grokProject = Join-Path $root 'integrations\Mezhs.Integrations.Grok\Mezhs.Integrations.Grok.csproj'
$grokIntegration = Join-Path $root 'integrations\Mezhs.Integrations.Grok\GrokIntegration.cs'
$grokBrowser = Join-Path $root 'integrations\Mezhs.Integrations.Grok\browser\grok.ts'
$accountSession = Join-Path $root 'src\Mezhs.Integration.Browser\BrowserAccountSession.cs'
$browserContract = Join-Path $root 'src\Mezhs.Integration.Browser\BrowserModule.d.ts'
foreach ($file in @($grokProject, $grokIntegration, $grokBrowser, $accountSession, $browserContract)) {
    if (-not (Test-Path -LiteralPath $file)) {
        throw "Missing Grok architecture file: $file"
    }
}

$accountBase = Get-Content (Join-Path $root 'src/Mezhs.Integration.Browser/BrowserAccountIntegrationBase.cs') -Raw
if ($accountBase -notmatch 'AccountSession\.UseAsync\(' -or $accountBase -notmatch 'AccountSession\.UseAuthorizedAsync' -or $accountBase -notmatch 'sealed override Task<PromptResult> SendCoreAsync') {
    throw 'Account base must own authorized model discovery and turn execution.'
}
$grok = Get-Content $grokIntegration -Raw
if ($grok -notmatch '\[Integration\("grok-web-account"\)\]') {
    throw 'Grok account integration is not registered directly.'
}
if ($grok -notmatch 'GrokAccountIntegration\s*:\s*BrowserAccountIntegrationBase' -or
    $grok -notmatch 'SendAccountTurnAsync\(' -or
    $grok -match 'private readonly BrowserAccountSession _session') {
    throw 'Grok account integration must reuse the base-owned session and login contract.'
}
if ($grok -match 'RemoteChatUrl.*\?\s*"newChat"\s*:\s*"send"' -or $grok -match 'new GrokSendRequest\([^\)]*ChatUrl') {
    throw 'Grok account sending incorrectly depends on remote-browser continuation state.'
}

$grokBrowserSource = Get-Content $grokBrowser -Raw
if ($grokBrowserSource -notmatch 'pageOperations' -or $grokBrowserSource -match 'executeJavaScript') {
    throw 'Grok provider behavior is not attached through browser page operations.'
}
if ($grokBrowserSource -notmatch '/rest/modes' -or
    $grokBrowserSource -notmatch 'selectModel') {
    throw 'Grok model discovery/selection is not integration-owned.'
}
$grokOperationalSource = $grokBrowserSource -creplace '(?m)^ +rendererSubmissions: \["/rest/app-chat/conversations/new"\],\r?$', ''
if ($grokOperationalSource -match '/rest/app-chat/conversations/new') {
    throw 'Grok chat regressed to a hand-written app-chat request that can be rejected by anti-bot rules.'
}
if ($grokBrowserSource -notmatch 'model-select-trigger' -or
    $grokBrowserSource -notmatch 'pointerdown' -or
    $grokBrowserSource -notmatch 'chat-submit') {
    throw 'Grok native UI send does not use the current provider interaction hooks.'
}
$browserContractSource = Get-Content $browserContract -Raw
if ($browserContractSource -notmatch 'interface BrowserPage' -or
    $browserContractSource -notmatch 'pageOperations') {
    throw 'Shared browser TypeScript contract does not define page operations.'
}

$chatGpt = Get-Content (Join-Path $root 'integrations\Mezhs.Integrations.ChatGpt\ChatGptIntegration.cs') -Raw
if ($chatGpt -notmatch 'ChatGptAccountIntegration\s*\([^)]*\)\s*:\s*HttpAccountIntegrationBase<ChatGptEndpoints>' -or
    $chatGpt -match 'SendAccountTurnAsync\(' -or
    $chatGpt -match 'private readonly BrowserAccountSession _session') {
    throw 'ChatGPT account must reuse the base-owned browser session.'
}

$apiProject = Get-Content (Join-Path $root 'src\Mezhs.Api\Mezhs.Api.csproj') -Raw
if ($apiProject -notmatch 'Mezhs\.Integrations\.Grok') {
    throw 'Grok integration DLL is not included in API output.'
}

$config = Get-Content (Join-Path $root 'mezhs.yaml') -Raw
if ($config -notmatch '(?m)^\s*- id: grok-account\s*$' -or
    $config -notmatch '(?m)^\s*integration: grok-web-account\s*$') {
    throw 'Default Grok account connection is missing.'
}

Write-Host 'PASS: Grok stays integration-owned, discovers modes semantically, and uses the native UI for anti-bot-safe sending.'
