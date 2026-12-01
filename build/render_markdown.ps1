# Use the CommonMark parser shipped with PowerShell 7. Return rendered fragments in input order.
$ErrorActionPreference = 'Stop'
Import-Module Microsoft.PowerShell.Utility
[Console]::InputEncoding = [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$fragments = foreach ($text in (ConvertFrom-Json -NoEnumerate -InputObject ([Console]::In.ReadToEnd()))) {
    $text = $text.TrimStart([char]0xfeff)
    $document = [Markdig.Markdown]::Parse($text)
    $supported = $text -notmatch '\A(?:---|\+\+\+)[ \t]*(?:\r?\n|$)'
    foreach ($node in @([Markdig.Syntax.MarkdownObjectExtensions]::Descendants($document))) {
        if ($node -is [Markdig.Syntax.HtmlBlock]) { $raw = $node.Lines.ToString() }
        elseif ($node -is [Markdig.Syntax.Inlines.HtmlInline]) { $raw = $node.Tag }
        else { continue }
        if ($raw -cnotmatch '(?s)\A\s*<!--(?:(?!-->).)*-->\s*\z') {
            $supported = $false
            break
        }
        if ($node -is [Markdig.Syntax.HtmlBlock]) { $null = $node.Parent.Remove($node) }
        else { $node.Remove() }
    }
    if ($supported) { [Markdig.Markdown]::ToHtml($document, [Markdig.MarkdownPipeline]$null) }
    else { $null }
}
ConvertTo-Json -InputObject @($fragments) -Compress
