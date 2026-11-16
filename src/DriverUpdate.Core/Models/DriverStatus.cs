namespace DriverUpdate.Core.Models
{
    public enum DriverStatus
    {
        NotChecked,       // Ainda não verificado
        Checking,         // Em verificação
        UpToDate,         // Versão atual é a mais recente
        UpdateAvailable,  // Atualização disponível encontrada
        NotFound,         // Não encontrado no catálogo para este SO
        Error             // Falha ao consultar
    }
}
