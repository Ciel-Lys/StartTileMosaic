param([string]$Exe = (Join-Path $PSScriptRoot '..\dist\TileGenie.exe'))
# Desktop .NET is required for the WinForms editor. No certificate, app installation or live pins.
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop' -or [Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
    & powershell.exe -NoProfile -STA -File $PSCommandPath -Exe $Exe
    if ($LASTEXITCODE) { throw 'Regression suite failed' }
    return
}
Add-Type -AssemblyName System.Windows.Forms
[Windows.Forms.Application]::EnableVisualStyles()
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Exe).Path)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$static = [Reflection.BindingFlags]'Static,NonPublic'
$checks = 0
function Assert-Check($condition, $label) {
    if (!$condition) { throw "FAILED $label" }
    $script:checks++
}
function Get-FieldValue($object, $name) {
    return ,$object.GetType().GetField($name, $flags).GetValue($object)
}
function Invoke-Editor($object, $name, [object[]]$parameters = @()) {
    for ($i = 0; $i -lt $parameters.Length; $i++) {
        if ($null -ne $parameters[$i]) { $parameters[$i] = $parameters[$i].PSObject.BaseObject }
    }
    try { $object.GetType().GetMethod($name, $flags).Invoke($object, $parameters) }
    catch { throw "$name failed. $_" }
}
function Send-PointerEvent($name, $button, $x, $y, $clicks = 1) {
    $mouse = [Windows.Forms.MouseEventArgs]::new($button,$clicks,[int]($x*$dpi),[int]($y*$dpi),0)
    Invoke-Editor $canvas $name @($mouse)
}
function Set-Website($value) {
    $box.Text = $value
    Assert-Check (Invoke-Editor $form CommitWebsite) "Commit $value"
}
$base = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$scratch = Join-Path $base ('TileGenie-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
try {
    $source = Join-Path $scratch 'input.png'
    $image = [Drawing.Bitmap]::new(720,480)
    $image.Save($source,[Drawing.Imaging.ImageFormat]::Png)
    $form = [TileMosaic.GenieForm]::new($scratch,$null)
    $form.ShowInTaskbar = $false
    $form.Opacity = 0
    $form.Show()
    [Windows.Forms.Application]::DoEvents()
    $canvas = Get-FieldValue $form canvas
    $box = Get-FieldValue $form bindingValue
    Invoke-Editor $canvas SetFreeMode @($false)
    $dpi = Get-FieldValue $canvas dpi
    $first = [Drawing.Point]::Empty
    $url = 'https://example.com'
    Set-Website $url
    $canvas.SelectTile($first)
    Set-Website 'https://example.org'
    $canvas.SelectTile($null)
    $box.Text = 'http:'
    Assert-Check (!(Invoke-Editor $form CommitWebsite)) 'invalid draft'
    Assert-Check ($canvas.Settings.TileBindings.Count -eq 1) 'draft preserves override'
    Set-Website $url
    Assert-Check ($canvas.Settings.TileBindings.Count -eq 1) 'unchanged global'
    $canvas.SelectTile($first)
    Set-Website ''
    Assert-Check ($box.Text -eq $url -and !$canvas.Settings.TileBindings.Count) 'clear inherits'
    Invoke-Editor $form RestoreEdit @($false)
    Assert-Check ($box.Text -eq 'https://example.org') 'undo override'
    $canvas.SelectTile($null)
    Invoke-Editor $form BindFile @($source)
    Assert-Check ($box.ReadOnly -and $box.Text -eq 'input.png' -and !$canvas.Settings.TileBindings.Count) 'global file'
    Invoke-Editor $form EditWebsiteBinding
    Set-Website ''
    Assert-Check ($null -eq $canvas.Settings.DefaultBinding) 'no hidden file'
    Invoke-Editor $form RestoreEdit @($false)
    Assert-Check $box.ReadOnly 'undo clear'
    Invoke-Editor $form RestoreEdit @($true)
    Assert-Check (!$box.ReadOnly) 'redo clear'
    Invoke-Editor $canvas SetFreeMode @($true)
    foreach ($shape in 'Medium','Medium') { Invoke-Editor $canvas AddFreeTile @([TileMosaic.TileShape]$shape) }
    Set-Website 'https://example.net'
    Invoke-Editor $canvas SetFreeMode @($false)
    Set-Website $url
    Invoke-Editor $canvas SetFreeMode @($true)
    Assert-Check ($null -eq $canvas.Settings.FreeLayout[1].Binding) 'overwrite inactive layout'
    Invoke-Editor $form RestoreEdit @($false)
    Invoke-Editor $canvas SetFreeMode @($true)
    Assert-Check ($canvas.Settings.FreeLayout[1].Binding.Target -eq 'https://example.net') 'undo inactive layout'
    Send-PointerEvent OnMouseDown Right 130 180
    Send-PointerEvent OnMouseUp Right 290 180
    Assert-Check ($canvas.Settings.TileCount -eq 2) 'right release on other tile'
    Send-PointerEvent OnMouseDown Right 290 180
    Send-PointerEvent OnMouseUp Right 290 180
    Assert-Check ($canvas.Settings.TileCount -eq 1) 'right delete'
    Invoke-Editor $form RestoreEdit @($false)
    $canvas.SelectTile($first)
    Send-PointerEvent OnMouseDown Left 130 180
    Invoke-Editor $canvas ArmTileMove @($null,[EventArgs]::Empty)
    Send-PointerEvent OnMouseMove Left 286 180
    Assert-Check (!(Get-FieldValue $canvas validDrop)) 'overlap rejected'
    Send-PointerEvent OnMouseMove Left 130 336
    Assert-Check (Get-FieldValue $canvas validDrop) 'valid drag'
    Assert-Check (Invoke-Editor $canvas CancelGesture) 'cancel drag'
    Send-PointerEvent OnMouseUp Left 130 336
    Assert-Check ($canvas.Settings.FreeLayout[0].Position -eq $first) 'cancel preserves tile'
    Send-PointerEvent OnMouseDown Left 130 180
    Invoke-Editor $canvas ArmTileMove @($null,[EventArgs]::Empty)
    Send-PointerEvent OnMouseMove Left 130 336
    Send-PointerEvent OnMouseUp Left 130 336
    Assert-Check ($canvas.Settings.FreeLayout[0].Position.Y -eq 1) 'long press move'
    Invoke-Editor $canvas ChangeFreeTile @($true,[TileMosaic.TileShape]::Large)
    Assert-Check ($canvas.Settings.FreeLayout[0].Shape -eq 'Large') 'resize selected'
    Invoke-Editor $form RestoreEdit @($false)
    Assert-Check ($canvas.Settings.FreeLayout[0].Shape -eq 'Medium') 'undo resize'
    Invoke-Editor $canvas SetFreeMode @($false)
    $files = [string[]]@($source,$source,$source)
    Invoke-Editor $form AddFiles (,$files)
    Assert-Check ($null -ne $canvas.Picture) 'preview decoded'
    $cursor = [Drawing.Point]::new([int](180*$dpi),[int](200*$dpi))
    $original = [TileMosaic.Images]::Crop($canvas.Picture.Size,$canvas.Settings)
    Invoke-Editor $canvas ZoomBy @([single]0.5,$cursor)
    $zoomed = [TileMosaic.Images]::Crop($canvas.Picture.Size,$canvas.Settings)
    $x = ($cursor.X/$dpi-60)/$canvas.Settings.Width
    $y = ($cursor.Y/$dpi-108)/$canvas.Settings.Height
    Assert-Check ([Math]::Abs($zoomed.X-$original.X+$x*($zoomed.Width-$original.Width)) -lt 0.1) 'zoom anchor x'
    Assert-Check ([Math]::Abs($zoomed.Y-$original.Y+$y*($zoomed.Height-$original.Height)) -lt 0.1) 'zoom anchor y'
    Send-PointerEvent OnMouseDown Left 180 200 2
    Assert-Check ($canvas.Settings.Zoom -eq 1) 'double click reset'
    Invoke-Editor $form RestoreEdit @($false)
    Assert-Check ($canvas.Settings.Zoom -eq 1.5) 'undo reset'
    $startX = $canvas.Settings.PanX
    Send-PointerEvent OnMouseDown Left 180 200
    Send-PointerEvent OnMouseMove Left 220 200
    Assert-Check ($canvas.Settings.PanX -ne $startX) 'pan preview'
    Assert-Check (Invoke-Editor $canvas CancelGesture) 'cancel crop'
    Assert-Check ($canvas.Settings.PanX -eq $startX -and (Get-FieldValue $form redo).Count -eq 1) 'cancel preserves redo'
    Send-PointerEvent OnMouseDown Left 180 200
    Send-PointerEvent OnMouseMove Left 220 200
    Send-PointerEvent OnMouseUp Left 220 200
    Assert-Check ($canvas.Settings.PanX -ne $startX) 'commit crop'
    Invoke-Editor $form RestoreEdit @($false)
    Assert-Check ($canvas.Settings.PanX -eq $startX) 'undo crop'
    Invoke-Editor $form MovePhoto @(2)
    Assert-Check ((Get-FieldValue $form selected) -eq 2 -and $canvas.Settings.Zoom -eq 1.5) 'move photo with crop'
    Invoke-Editor $form RemovePhoto
    Invoke-Editor $form RestoreEdit @($false)
    Assert-Check ($canvas.Settings.Zoom -eq 1.5 -and (Get-FieldValue $form photos).Count -eq 3) 'undo remove photo'
    (Get-FieldValue $form shuffle).Checked = $true
    $seed = $canvas.Settings.ShuffleSeed
    Assert-Check ($seed -gt 0) 'shuffle enabled'
    (Get-FieldValue $form previewButton).PerformClick()
    Assert-Check ((Get-FieldValue $form previewTimer).Enabled) 'preview starts'
    (Get-FieldValue $form previewButton).PerformClick()
    Assert-Check (!(Get-FieldValue $form previewTimer).Enabled) 'preview pauses'
    Invoke-Editor $form ToggleFit
    Assert-Check (Get-FieldValue $canvas Fit) 'fit'
    Invoke-Editor $form ToggleFit
    Assert-Check (!(Get-FieldValue $canvas Fit)) 'actual size'
    $palette = $assembly.GetType('TileMosaic.EditorTheme')
    $language = $assembly.GetType('TileMosaic.UiText')
    foreach ($dark in $false,$true) {
        $palette.GetMethod('SetPalette',$static).Invoke($null,@($dark))
        Invoke-Editor $form ApplyPalette
        foreach ($english in $true,$false) {
            $language.GetMethod('Select').Invoke($null,@($english))
            Invoke-Editor $form ApplyLanguage
            $bitmap = [Drawing.Bitmap]::new($form.Width,$form.Height)
            try {
                $form.DrawToBitmap($bitmap,[Drawing.Rectangle]::new(0,0,$bitmap.Width,$bitmap.Height))
                Assert-Check (($form.BackColor.GetBrightness() -lt 0.5) -eq $dark) 'theme and locale render'
            } finally { $bitmap.Dispose() }
        }
    }
    $model = $canvas.Settings.Copy()
    $model.Frames.Clear()
    foreach ($n in 1..3) { $model.Frames.Add([TileMosaic.FrameCrop]::new()) }
    $project = [TileMosaic.PackageBuilder]::Generate($model,[Drawing.Bitmap[]]@($image,$image,$image),$scratch)
    $folder = $project.DirectoryPath
    $loaded = [TileMosaic.Project]::Load((Join-Path $folder 'project.xml'))
    Assert-Check ($loaded.ShuffleSeed -eq $seed -and $loaded.Frames.Count -eq 3) 'project round trip'
    Assert-Check (Test-Path -LiteralPath (Join-Path $folder 'Package\Assets\Tile001-Wide.png')) 'wide logo'
    Assert-Check (Test-Path -LiteralPath (Join-Path $folder 'Package\Assets\F002-Tile002-150.png')) 'rotation image'
    Assert-Check (!(Get-ChildItem -LiteralPath (Join-Path $folder 'Package\Assets') -Filter 'F000*')) 'no duplicate first image'
    Assert-Check ((Get-Content -LiteralPath (Join-Path $folder 'Package\config.js') -Raw) -match 'baseFirst:true') 'config uses first image'
    $failed = $false
    $broken = [Drawing.Bitmap]::new(16,16)
    $broken.Dispose()
    try { $null = [TileMosaic.PackageBuilder]::Generate($model,[Drawing.Bitmap[]]@($image,$broken,$image),$scratch) }
    catch { $failed = $true }
    Assert-Check ($failed -and !(Get-ChildItem -LiteralPath $scratch -Filter '*.building')) 'rollback failed export'
    Assert-Check (Test-Path -LiteralPath $folder) 'other projects unaffected'
    $more = [string[]](@($source) * 17)
    Invoke-Editor $form AddFiles (,$more)
    $photos = Get-FieldValue $form photos
    Assert-Check ($photos.Count -eq 20) '20 photos'
    Assert-Check (($photos | Where-Object { $_.Thumbnail.Width -gt 160 -or $_.Thumbnail.Height -gt 160 }).Count -eq 0) 'thumbnail bounds'
    for ($i = 0; $i -lt 45; $i++) { Invoke-Editor $form MovePhoto @($(if ($i % 2) { -1 } else { 1 })) }
    Assert-Check ((Get-FieldValue $form undo).Count -eq 40) 'bounded edit history'
    $interval = Get-FieldValue $form interval
    $interval.SelectedIndex = $interval.Items.Count-1
    (Get-FieldValue $form customMinutes).Value = 13
    Assert-Check ($form.GetType().GetProperty('SelectedCycleMinutes',$flags).GetValue($form,$null) -eq 13) 'custom interval'
    Write-Output "PASS $checks editor and export checks"
} finally {
    if ($form) { $form.Dispose() }
    if ($image) { $image.Dispose() }
    $target = Get-Item -LiteralPath $scratch
    if ($target.Parent.FullName -eq $base.TrimEnd('\') -and $target.Name -match '^TileGenie-[0-9a-f]{32}$' -and
        !($target.Attributes -band [IO.FileAttributes]::ReparsePoint) -and
        !(Get-ChildItem -LiteralPath $target.FullName -Recurse -Force -Attributes ReparsePoint)) {
        Remove-Item -LiteralPath $target.FullName -Force -Recurse
    }
}
