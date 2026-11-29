# Recorrido de la cinta de auspiciadores del marcador del público, en el escritorio interactivo.
# Usa exclusivamente datos nuevos bajo artifacts y las imágenes genéricas de samples\identidad-ejemplo.
# No envía teclas ni mueve el ratón: opera AutomationId con UI Automation; el diálogo «Abrir» de
# Windows recibe mensajes dirigidos (WM_SETTEXT al campo y BM_CLICK al botón).
#  1. Plantilla de ejemplo (3 auspiciadores): entran en la franja, quedan quietos y sin copia.
#  2. Ocho auspiciadores: no entran, avanzan de derecha a izquierda y aparece la copia de la fila.
[CmdletBinding()]
param(
    [string]$Ejecutable
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'entorno.ps1')
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -Namespace CintaAuspiciadores -Name Win32 -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern System.IntPtr SendMessage(System.IntPtr hWnd, int msg, System.IntPtr wParam, string lParam);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool PostMessage(System.IntPtr hWnd, int msg, System.IntPtr wParam, System.IntPtr lParam);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool PrintWindow(System.IntPtr hWnd, System.IntPtr hdc, uint flags);
'@

$raizProyecto = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$muestras = Join-Path $raizProyecto 'samples\identidad-ejemplo'
$salida = Join-Path $raizProyecto ('artifacts\verificacion-cinta-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $salida
if (-not $Ejecutable) {
    $Ejecutable = Join-Path $raizProyecto 'src\FDNDA.Waterpolo.Desktop\bin\Release\net10.0-windows\FDNDA.Waterpolo.exe'
}
$registro = [Collections.Generic.List[string]]::new()
$proceso = $null
$AE = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]

function Condicion($propiedad, $valor) { [System.Windows.Automation.PropertyCondition]::new($propiedad, $valor) }

function Buscar-Id($ventana, [string]$id) {
    $control = $ventana.FindFirst($Scope::Descendants, (Condicion $AE::AutomationIdProperty $id))
    if ($null -eq $control) { throw "No se encontró el control $id." }
    return $control
}

function Existe($ventana, [string]$id) {
    $control = $ventana.FindFirst($Scope::Descendants, (Condicion $AE::AutomationIdProperty $id))
    return $null -ne $control -and -not $control.Current.IsOffscreen
}

function Esperar([scriptblock]$condicion, [string]$descripcion) {
    for ($intento = 0; $intento -lt 150; $intento++) {
        try { if (& $condicion) { return } } catch { }
        Start-Sleep -Milliseconds 100
    }
    throw "No se cumplió: $descripcion."
}

function Pulsar($ventana, [string]$id) {
    $control = Buscar-Id $ventana $id
    $item = $null
    if ($control.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$item)) { $item.ScrollIntoView() }
    if (-not $control.Current.IsEnabled) { throw "La acción $id está deshabilitada." }
    $control.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Pestana([string]$id) {
    (Buscar-Id $mesa $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

function Texto($ventana, [string]$id) { (Buscar-Id $ventana $id).Current.Name }

function Valor($ventana, [string]$id) {
    (Buscar-Id $ventana $id).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
}

function Elementos($control) {
    $condicion = [System.Windows.Automation.OrCondition]::new(
        (Condicion $AE::ControlTypeProperty $CT::ListItem), (Condicion $AE::ControlTypeProperty $CT::DataItem))
    return ,$control.FindAll($Scope::Descendants, $condicion)
}

function Ventana-Del-Proceso([scriptblock]$filtro) {
    foreach ($v in $AE::RootElement.FindAll($Scope::Descendants, [System.Windows.Automation.AndCondition]::new(
            (Condicion $AE::ProcessIdProperty $proceso.Id), (Condicion $AE::ControlTypeProperty $CT::Window)))) {
        if (& $filtro $v) { return $v }
    }
    return $null
}

function Esperar-Ventana([scriptblock]$filtro, [string]$descripcion) {
    $script:hallada = $null
    Esperar { $script:hallada = Ventana-Del-Proceso $filtro; $null -ne $script:hallada } $descripcion
    return $script:hallada
}

# Elige un archivo en el diálogo «Abrir» que ya abrió la acción anterior.
function Abrir-Archivo([string]$ruta) {
    $dialogo = Esperar-Ventana { param($v) $v.Current.ClassName -eq '#32770' } 'abrir el diálogo de archivo'
    $script:campo = $null
    Esperar {
        $script:campo = $dialogo.FindFirst($Scope::Descendants, [System.Windows.Automation.AndCondition]::new(
            (Condicion $AE::AutomationIdProperty '1148'), (Condicion $AE::ClassNameProperty 'Edit')))
        $null -ne $script:campo
    } 'campo Nombre de archivo del diálogo'
    $null = [CintaAuspiciadores.Win32]::SendMessage([IntPtr]$script:campo.Current.NativeWindowHandle, 0x000C, [IntPtr]::Zero, $ruta)
    $abrir = $dialogo.FindFirst($Scope::Children, [System.Windows.Automation.AndCondition]::new(
        (Condicion $AE::AutomationIdProperty '1'), (Condicion $AE::ClassNameProperty 'Button')))
    $null = [CintaAuspiciadores.Win32]::PostMessage([IntPtr]$abrir.Current.NativeWindowHandle, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
    Esperar { $null -eq (Ventana-Del-Proceso { param($v) $v.Current.ClassName -eq '#32770' }) } 'cerrar el diálogo de archivo'
}

# PrintWindow copia el contenido de la ventana aunque otra la tape: el marcador no toma el foco.
function Capturar($ventana, [string]$nombre) {
    $rect = $ventana.Current.BoundingRectangle
    $bitmap = [Drawing.Bitmap]::new([int]$rect.Width, [int]$rect.Height)
    $grafico = [Drawing.Graphics]::FromImage($bitmap)
    $hdc = $grafico.GetHdc()
    try {
        $null = [CintaAuspiciadores.Win32]::PrintWindow([IntPtr]$ventana.Current.NativeWindowHandle, $hdc, 2)
    } finally {
        $grafico.ReleaseHdc($hdc)
        $grafico.Dispose()
    }
    try { $bitmap.Save((Join-Path $salida $nombre), [Drawing.Imaging.ImageFormat]::Png) } finally { $bitmap.Dispose() }
}

function Abrir-Marcador {
    Pulsar $mesa 'OpenScoreboard'
    return Esperar-Ventana { param($v) $v.Current.Name -eq 'Marcador — Waterpolo FDNDA' } 'abrir el marcador'
}

function Cerrar-Marcador {
    Pulsar $mesa 'CloseScoreboard'
    Esperar { $null -eq (Ventana-Del-Proceso { param($v) $v.Current.Name -eq 'Marcador — Waterpolo FDNDA' }) } 'cerrar el marcador'
}

function Logos($publico, [string]$id) {
    $fila = $publico.FindFirst($Scope::Descendants, (Condicion $AE::AutomationIdProperty $id))
    if ($null -eq $fila) { return ,@() }
    return ,@($fila.FindAll($Scope::Descendants, (Condicion $AE::ControlTypeProperty $CT::Image)))
}

function Primer-Logo-X($publico) { (Logos $publico 'PublicSponsors')[0].Current.BoundingRectangle.X }

function Editar-Identidad([scriptblock]$acciones) {
    (Elementos (Buscar-Id $mesa 'TournamentList'))[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Pulsar $mesa 'EditIdentity'
    $script:identidad = Esperar-Ventana { param($v) $v.Current.Name -like 'Identidad y plantilla*' } 'abrir el editor de identidad'
    & $acciones
    Pulsar $script:identidad 'SaveIdentity'
    Esperar { $null -eq (Ventana-Del-Proceso { param($v) $v.Current.Name -like 'Identidad y plantilla*' }) } 'cerrar el editor'
}

try {
    $datos = Join-Path $salida 'datos'
    $proceso = Start-Process -FilePath $Ejecutable -ArgumentList @('--perfil', 'demo', '--datos', ('"' + $datos + '"'), '--operador', '"Prueba cinta"') -PassThru
    $script:mesa = $null
    Esperar {
        $script:mesa = $AE::RootElement.FindFirst($Scope::Children, [System.Windows.Automation.AndCondition]::new(
            (Condicion $AE::ProcessIdProperty $proceso.Id), (Condicion $AE::NameProperty 'Marcador de Waterpolo FDNDA — Mesa')))
        $null -ne $script:mesa -and (Buscar-Id $script:mesa 'StartMatch').Current.IsEnabled
    } 'abrir la mesa con el partido demo cargado'
    $registro.Add('Mesa abierta con datos aislados: ' + $datos)

    # 1. Plantilla de ejemplo: tres auspiciadores que entran en la franja.
    Pestana 'CatalogTab'
    Editar-Identidad {
        Pulsar $script:identidad 'UseExampleIdentity'
        Esperar { (Texto $script:identidad 'IdentitySponsorsTitle') -like 'Auspiciadores (3 de 8)*' } 'plantilla de ejemplo con 3 auspiciadores'
    }
    Pestana 'MesaTab'
    $publico = Abrir-Marcador
    Esperar { (Logos $publico 'PublicSponsors').Count -eq 3 } 'tres logos en el marcador'
    Start-Sleep -Milliseconds 800
    $x1 = Primer-Logo-X $publico
    Start-Sleep -Milliseconds 1500
    $x2 = Primer-Logo-X $publico
    if ([Math]::Abs($x2 - $x1) -gt 0.5) { throw "Con 3 logos la franja se movió ($x1 -> $x2)." }
    if (Existe $publico 'PublicSponsorsCopy') { throw 'Con 3 logos se muestra la copia de la fila.' }
    $registro.Add("3 auspiciadores -> quietos (primer logo en x=$x1 en ambas lecturas), sin copia de la fila.")
    Capturar $publico 'cinta-3-quieta.png'
    Cerrar-Marcador

    # 2. Ocho auspiciadores: no entran y avanzan en cinta continua.
    Pestana 'CatalogTab'
    Editar-Identidad {
        foreach ($archivo in 'auspiciador-a-ejemplo.png', 'auspiciador-b-ejemplo.png', 'auspiciador-c-ejemplo.png', 'auspiciador-a-ejemplo.png', 'auspiciador-b-ejemplo.png') {
            Pulsar $script:identidad 'AddSponsor'
            Abrir-Archivo (Join-Path $muestras $archivo)
        }
        Esperar { (Texto $script:identidad 'IdentitySponsorsTitle') -like 'Auspiciadores (8 de 8)*' } 'ocho auspiciadores'
    }
    Pestana 'MesaTab'
    $publico = Abrir-Marcador
    Esperar { (Logos $publico 'PublicSponsors').Count -eq 8 } 'ocho logos en el marcador'
    Esperar { Existe $publico 'PublicSponsorsCopy' } 'copia de la fila visible'
    Start-Sleep -Milliseconds 800
    $x1 = Primer-Logo-X $publico
    Capturar $publico 'cinta-8-a.png'
    Start-Sleep -Milliseconds 2000
    $x2 = Primer-Logo-X $publico
    Capturar $publico 'cinta-8-b.png'
    if ($x2 -ge $x1) { throw "Con 8 logos la cinta no avanzó a la izquierda ($x1 -> $x2)." }
    $registro.Add("8 auspiciadores -> cinta en marcha: primer logo de x=$x1 a x=$x2 en ~2 s; copia de la fila visible.")

    # 3. Con el partido en juego, los relojes siguen visibles con la cinta en marcha.
    Pulsar $mesa 'StartMatch'
    Esperar { Existe $publico 'PublicGameClock' } 'relojes visibles en el marcador'
    Capturar $publico 'cinta-8-en-juego.png'
    if (-not (Existe $publico 'PublicGameClock')) { throw 'Con la cinta en marcha no se ve el reloj de partido.' }
    $registro.Add('Reloj de partido visible con la cinta en marcha.')
    $registro.Add('RECORRIDO COMPLETO')
} finally {
    $registro | Set-Content -Encoding UTF8 (Join-Path $salida 'recorrido.txt')
    if ($null -ne $proceso -and -not $proceso.HasExited) {
        $null = $proceso.CloseMainWindow()
        if (-not $proceso.WaitForExit(5000)) { $proceso.Kill() }
    }
    Write-Output "Salida: $salida"
}
