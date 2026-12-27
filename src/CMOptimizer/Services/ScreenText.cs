using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using CMOptimizer.Core;

namespace CMOptimizer.Services
{
    /// <summary>Lê o texto de uma imagem com o reconhecimento que já vem no Windows. Nada sai do PC.</summary>
    public static class ScreenText
    {
        // O reconhecimento é uma API moderna do Windows; o PowerShell faz a ponte sem precisar de bibliotecas.
        private const string Script = @"
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.SoftwareBitmap, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Storage.Streams.RandomAccessStream, Windows.Storage.Streams, ContentType = WindowsRuntime]
$asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
function Esperar($op, $tipo) { $t = $asTask.MakeGenericMethod($tipo).Invoke($null, @($op)); $null = $t.Wait(20000); $t.Result }
$arquivo = Esperar ([Windows.Storage.StorageFile]::GetFileFromPathAsync('{0}')) ([Windows.Storage.StorageFile])
$fluxo = Esperar ($arquivo.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$leitor = Esperar ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($fluxo)) ([Windows.Graphics.Imaging.BitmapDecoder])
$imagem = Esperar ($leitor.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
$motor = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if ($null -eq $motor) { [Console]::Error.WriteLine('sem-idioma'); exit 3 }
$r = Esperar ($motor.RecognizeAsync($imagem)) ([Windows.Media.Ocr.OcrResult])
$r.Lines | ForEach-Object { $_.Text }
$fluxo.Dispose()";

        public static async Task<string> Read(Bitmap picture)
        {
            var file = Path.Combine(Path.GetTempPath(), "cmo-texto-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (picture)
                {
                    // Letra pequena é lida melhor ampliada; a API aceita até 2600 pixels por lado.
                    double k = Math.Min(2.5, 2500d / Math.Max(picture.Width, picture.Height));
                    if (k > 1.2)
                    {
                        using var big = new Bitmap((int)(picture.Width * k), (int)(picture.Height * k));
                        using (var g = Graphics.FromImage(big))
                        {
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.DrawImage(picture, 0, 0, big.Width, big.Height);
                        }
                        big.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    else picture.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                }
                var r = await Runner.PowerShell(Script.Replace("{0}", file.Replace("'", "''")), default, 40_000);
                if (r.Error.Contains("sem-idioma")) throw new InvalidOperationException("O reconhecimento de texto não está instalado para o seu idioma. Adicione em Configurações, Hora e idioma.");
                if (!r.Ok) throw new InvalidOperationException("O Windows não conseguiu ler a imagem.");
                return r.Output.Trim();
            }
            finally { try { File.Delete(file); } catch { } }
        }
    }
}
