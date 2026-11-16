namespace DriverUpdate.Core.Compat
{
    /// <summary>
    /// Resultado de um processo externo. Substitui a tupla (int, string) usada
    /// originalmente em DriverInstallerService.RunProcessAsync — ValueTuple nao
    /// existe no net35.
    /// </summary>
    public sealed class ProcessResult
    {
        public ProcessResult(int exitCode, string output)
        {
            ExitCode = exitCode;
            Output = output ?? string.Empty;
        }

        public int ExitCode { get; private set; }

        public string Output { get; private set; }

        public bool Success
        {
            get { return ExitCode == 0; }
        }

        /// <summary>Codigo 3010 = sucesso, reinicializacao necessaria.</summary>
        public bool RequiresReboot
        {
            get { return ExitCode == 3010; }
        }

        public override string ToString()
        {
            return "ExitCode=" + ExitCode + "; Output=" + Output;
        }
    }
}
