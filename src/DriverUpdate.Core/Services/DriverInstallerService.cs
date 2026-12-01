using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DriverUpdate.Core.Compat;
using DriverUpdate.Core.Services.Http;

namespace DriverUpdate.Core.Services
{
    public class InstallResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public bool RebootRequired { get; set; }
        public bool PackageAddedToStore { get; set; }
        public bool DeviceUpdated { get; set; }
    }

    public static class DriverInstallerService
    {
        private static readonly string TempBaseDir = Path.Combine(Path.GetTempPath(), "DriverUpdateApp");

        public static Action<string> LogCallback { get; set; }

        private static void Log(string message)
        {
            try
            {
                LogCallback?.Invoke(message);
                Debug.WriteLine($"[DriverInstallerService] {message}");
            }
            catch { }
        }

        /// <summary>
        /// Baixa um arquivo .cab a partir da URL e salva no caminho temporário utilizando streaming.
        /// </summary>
        public static async Task<string> DownloadCabAsync(string url, IProgress<int> progress = null)
        {
            Directory.CreateDirectory(TempBaseDir);
            string fileName = Path.GetFileName(new Uri(url).LocalPath);
            if (string.IsNullOrEmpty(fileName)) fileName = $"{Guid.NewGuid()}.cab";

            string targetPath = Path.Combine(TempBaseDir, fileName);
            Log($"Iniciando download do arquivo .cab: {url} -> {targetPath}");

            // O transporte grava em streaming direto no disco e reporta o percentual.
            Action<int> report = null;
            if (progress != null)
            {
                report = pct => progress.Report(pct);
            }

            try
            {
                await HttpTransportFactory.Shared.DownloadFileAsync(url, targetPath, report, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Log($"ERRO no download do .cab: {ex.Message}");
                throw;
            }

            long size = 0;
            try { size = new FileInfo(targetPath).Length; } catch { }
            Log($"Download concluído com sucesso: {targetPath} ({size} bytes salvos)");

            return targetPath;
        }

        /// <summary>
        /// Extrai um arquivo .cab usando o expand.exe nativo do Windows.
        /// </summary>
        public static async Task<string> ExtractCabAsync(string cabPath)
        {
            string extractDir = Path.Combine(TempBaseDir, "Extracted_" + Path.GetFileNameWithoutExtension(cabPath));
            if (Directory.Exists(extractDir))
            {
                try { Directory.Delete(extractDir, true); } catch { }
            }
            Directory.CreateDirectory(extractDir);

            string args = $"\"{cabPath}\" -F:* \"{extractDir}\"";
            Log($"Extraindo arquivo CAB com expand.exe: {args}");
            ProcessResult expandResult = await RunProcessAsync("expand.exe", args);
            Log($"expand.exe finalizou [exitCode={expandResult.ExitCode}]");

            return extractDir;
        }

        /// <summary>
        /// Procura arquivos .inf em uma pasta e instala usando pnputil.exe de forma compatível com Windows 7, 10 e 11.
        /// </summary>
        public static async Task<InstallResult> InstallFromFolderAsync(string folderPath)
        {
            Log($"Iniciando varredura de arquivos .inf para instalação na pasta: {folderPath}");
            if (!Directory.Exists(folderPath))
            {
                Log($"ERRO: Pasta não encontrada: {folderPath}");
                return new InstallResult { Success = false, Message = "Diretório não encontrado." };
            }

            var infFiles = Directory.GetFiles(folderPath, "*.inf", SearchOption.AllDirectories);
            if (infFiles.Length == 0)
            {
                Log($"AVISO: Nenhum arquivo .inf encontrado na pasta {folderPath}");
                return new InstallResult { Success = false, Message = "Nenhum arquivo .inf encontrado na pasta informada." };
            }

            Log($"Encontrado(s) {infFiles.Length} arquivo(s) .inf:");
            foreach (var inf in infFiles)
            {
                Log($" - INF: {inf}");
            }

            var outputSummary = new StringBuilder();
            bool anySuccess = false;
            bool packageAdded = false;
            bool deviceUpdated = false;
            bool rebootNeeded = false;
            bool isWindows10OrLater = Environment.OSVersion.Version.Major >= 10;

            foreach (var inf in infFiles)
            {
                // No Windows 10/11 usa: /add-driver <inf> /install
                // No Windows 7/8/8.1 usa: -i -a <inf>
                string args = isWindows10OrLater
                    ? $"/add-driver \"{inf}\" /install"
                    : $"-i -a \"{inf}\"";

                Log($"Executando: pnputil.exe {args}");
                ProcessResult pnpResult = await RunProcessAsync("pnputil.exe", args);
                int exitCode = pnpResult.ExitCode;
                string output = pnpResult.Output;
                Log($"pnputil.exe [exitCode={exitCode}]:\r\n{output.Trim()}");

                outputSummary.AppendLine($"[{Path.GetFileName(inf)}] (Código {exitCode})");
                outputSummary.AppendLine(output.Trim());

                // No pnputil, valida se houve sucesso real ou adição ao driverstore
                bool hasSuccessKeywords = output.IndexOf("sucesso", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         output.IndexOf("success", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         output.IndexOf("adicionado", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         output.IndexOf("êxito", StringComparison.OrdinalIgnoreCase) >= 0;

                // Detecta se o pnputil realmente aplicou o pacote a algum dispositivo
                bool hasDeviceBindingKeywords = output.IndexOf("atualizado no dispositivo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                output.IndexOf("updated on device", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                output.IndexOf("instalado no dispositivo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                output.IndexOf("installed on device", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                output.IndexOf("Driver package installed", StringComparison.OrdinalIgnoreCase) >= 0;

                // Detecta erro explícito de acesso negado (falta de privilégio admin)
                if (output.IndexOf("Acesso negado", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    output.IndexOf("Access is denied", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Log("ERRO CRÍTICO: pnputil falhou por falta de privilégios de Administrador (Acesso negado).");
                }

                if (exitCode == 0 || exitCode == 3010 || hasSuccessKeywords)
                {
                    anySuccess = true;
                    packageAdded = true;
                }

                if (hasDeviceBindingKeywords || exitCode == 3010)
                {
                    deviceUpdated = true;
                }

                if (output.IndexOf("reiniciar", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    output.IndexOf("reboot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    output.IndexOf("restart", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    exitCode == 3010) // 3010 = ERROR_SUCCESS_REBOOT_REQUIRED
                {
                    rebootNeeded = true;
                    deviceUpdated = true;
                }
            }

            Log($"Instalação concluída. Resultado final: Success={anySuccess}, PackageAdded={packageAdded}, DeviceUpdated={deviceUpdated}, RebootRequired={rebootNeeded}");
            return new InstallResult
            {
                Success = anySuccess,
                Message = outputSummary.ToString(),
                RebootRequired = rebootNeeded,
                PackageAddedToStore = packageAdded,
                DeviceUpdated = deviceUpdated
            };
        }

        /// <summary>
        /// Limpa arquivos temporários do download e extração para evitar consumo excessivo de disco.
        /// </summary>
        public static void CleanupTemp(string cabPath, string extractedDir)
        {
            try
            {
                if (!string.IsNullOrEmpty(cabPath) && File.Exists(cabPath))
                {
                    File.Delete(cabPath);
                }
            }
            catch { }

            try
            {
                if (!string.IsNullOrEmpty(extractedDir) && Directory.Exists(extractedDir))
                {
                    Directory.Delete(extractedDir, true);
                }
            }
            catch { }
        }

        /// <summary>
        /// Executa um processo de forma assíncrona blindada contra deadlocks em pipes de StandardOutput/Error.
        /// </summary>
        private static async Task<ProcessResult> RunProcessAsync(string exe, string args, int timeoutMs = 120000)
        {
            return await CompatTask.Run(() =>
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                var outputBuilder = new StringBuilder();
                var errorBuilder = new StringBuilder();

                using (var process = new Process { StartInfo = psi })
                using (var outputWaitHandle = new AutoResetEvent(false))
                using (var errorWaitHandle = new AutoResetEvent(false))
                {
                    process.OutputDataReceived += (s, e) =>
                    {
                        if (e.Data == null) outputWaitHandle.Set();
                        else outputBuilder.AppendLine(e.Data);
                    };

                    process.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data == null) errorWaitHandle.Set();
                        else errorBuilder.AppendLine(e.Data);
                    };

                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    if (process.WaitForExit(timeoutMs) &&
                        outputWaitHandle.WaitOne(timeoutMs) &&
                        errorWaitHandle.WaitOne(timeoutMs))
                    {
                        return new ProcessResult(
                            process.ExitCode,
                            outputBuilder.ToString() + "\n" + errorBuilder.ToString());
                    }

                    try { process.Kill(); } catch { }
                    return new ProcessResult(-1, "Timeout ao executar " + exe);
                }
            });
        }
    }
}
