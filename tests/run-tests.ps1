# Offline tests: dictionary lookups, flashcard scheduling and error messages.
# Build first, then: powershell -ExecutionPolicy Bypass -File .\tests\run-tests.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$asm = [Reflection.Assembly]::LoadFrom((Join-Path $root 'Linguix.exe'))
$any = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance'
$script:failed = 0

function Get-AppType($name) { $asm.GetType("Linguix.$name", $true) }
function Invoke-App($type, $method, [object[]]$arguments) { (Get-AppType $type).GetMethod($method, $any).Invoke($null, $arguments) }
function Set-AppField($type, $field, $value) { (Get-AppType $type).GetField($field, $any).SetValue($null, $value) }
function Get-Member2($object, $field) { $object.GetType().GetField($field, $any).GetValue($object) }
function Assert($name, $condition) {
    if ($condition) { "ok    $name" } else { "FAIL  $name"; $script:failed++ }
}

Set-AppField 'OfflineDict' 'FilePath' (Join-Path $root 'linguix-dict.dat')
Set-AppField 'Translator' 'ForceOffline' $true

# Persian and Pashto words are written as code points so this file stays plain ASCII
$khana = -join [char[]](0x062E, 0x0627, 0x0646, 0x0647)   # Persian: house
$kor   = -join [char[]](0x06A9, 0x0648, 0x0631)           # Pashto: house
$ketab = -join [char[]](0x06A9, 0x062A, 0x0627, 0x0628)   # Persian: book
$ketabArabicKaf = -join [char[]](0x0643, 0x062A, 0x0627, 0x0628)

function Get-Translation($text, $lang) { Invoke-App 'Translator' 'Translate' @($text, $lang, $false, $true) }

Assert 'English to Persian' ((Get-Member2 (Get-Translation 'house' 'fa') 'Text') -eq $khana)
Assert 'English to Pashto' ((Get-Member2 (Get-Translation 'house' 'ps') 'Text') -eq $kor)
Assert 'Persian to English' ((Get-Member2 (Get-Translation $khana 'fa') 'Text') -match 'house')
Assert 'plural finds its dictionary word' ((Get-Member2 (Get-Translation 'books' 'fa') 'Text') -eq $ketab)
Assert 'Arabic letter variant finds the Persian word' ((Get-Member2 (Get-Translation $ketabArabicKaf 'fa') 'Text') -match 'book')
Assert 'sentence offline gives an error, not a wrong answer' ((Get-Member2 (Get-Translation 'I was tired of waiting' 'fa') 'Error') -match '^No internet')

Assert 'rate limit is not reported as no internet' ((Invoke-App 'Translator' 'ConnectionError' @(429, $true)) -match 'limiting requests')
Assert 'server error shows its code' ((Invoke-App 'Translator' 'ConnectionError' @(503, $false)) -match '503')

$vocab = [IO.Path]::GetTempFileName()
try {
    Remove-Item $vocab
    Set-AppField 'Vocab' 'FilePath' $vocab
    $entry = Invoke-App 'Vocab' 'AddOrUpdate' @('reluctant', 'x', '', '', '', 'fa')
    function Get-DaysUntilDue { ((Get-Member2 $entry 'Due') - (Get-Date)).TotalDays }
    Invoke-App 'Vocab' 'Grade' @($entry, 1)
    Assert 'remembered once: due in 1 day' ([math]::Abs((Get-DaysUntilDue) - 1) -lt 0.01)
    Invoke-App 'Vocab' 'Grade' @($entry, 2)
    Assert 'then easy: due in 7 days' ([math]::Abs((Get-DaysUntilDue) - 7) -lt 0.01)
    Invoke-App 'Vocab' 'Grade' @($entry, 0)
    Assert 'forgotten: due in 10 minutes' ([math]::Abs((Get-DaysUntilDue) * 1440 - 10) -lt 1)
    Assert 'saved to the vocabulary file' ((Get-Content $vocab -Raw) -match 'reluctant')
} finally { Remove-Item $vocab -ErrorAction SilentlyContinue }

if ($script:failed) { "$($script:failed) test(s) failed"; exit 1 }
'All tests passed'
