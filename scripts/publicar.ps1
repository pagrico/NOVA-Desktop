# Publica una versión: sube el número, guarda, etiqueta y sube. GitHub hace las pruebas y el instalador.
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)
function Invoke-Git { git @args; if ($LASTEXITCODE -ne 0) { throw "git $($args[0]) ha fallado. No se ha publicado nada nuevo." } }
function Push-Version($tag) {
    Invoke-Git push --atomic origin main $tag
    Write-Host "`n$tag subida. En unos minutos aparecerá en NOVA > Ajustes > Actualizar." -ForegroundColor Green
    Write-Host 'Progreso: https://github.com/pagrico/NOVA-Desktop/actions'
}
try {
    if ((git branch --show-current) -ne 'main') { throw 'Cambia a la rama main antes de publicar.' }
    Invoke-Git fetch --quiet --tags origin
    if ([int](git rev-list --count HEAD..origin/main) -gt 0) { throw 'GitHub tiene cambios que no están aquí. Ejecuta «git pull» y vuelve a intentarlo.' }

    # Si la vez anterior falló la conexión, la versión ya está preparada: solo falta subirla.
    $ready = git tag --points-at HEAD | Select-Object -First 1
    if ($ready -and [int](git rev-list --count origin/main..HEAD) -gt 0) { Push-Version $ready; exit }

    $changes = git status --short
    if (-not $changes -and [int](git rev-list --count origin/main..HEAD) -eq 0) { Write-Host 'No hay cambios que publicar.'; exit }

    $file = Join-Path (Get-Location) 'Directory.Build.props'
    $text = [IO.File]::ReadAllText($file)
    $old = [version][regex]::Match($text, '<Version>(.+?)</Version>').Groups[1].Value
    $new = "$($old.Major).$($old.Minor).$($old.Build + 1)"
    Write-Host "Versión $old -> $new`n"
    if ($changes) { Write-Host 'Se subirán estos archivos a un repositorio PÚBLICO:'; $changes | ForEach-Object { Write-Host "  $_" } }
    $message = Read-Host "`n¿Qué ha cambiado? (vacío para cancelar)"
    if (-not $message.Trim()) { Write-Host 'Cancelado.'; exit }

    [IO.File]::WriteAllText($file, $text.Replace("<Version>$old</Version>", "<Version>$new</Version>"))
    Invoke-Git add -A
    Invoke-Git commit --quiet -m $message
    Invoke-Git tag "v$new"
    Push-Version "v$new"
}
catch { Write-Host "`n$($_.Exception.Message)" -ForegroundColor Red; exit 1 }
