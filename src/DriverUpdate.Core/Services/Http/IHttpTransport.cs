using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DriverUpdate.Core.Services.Http
{
    /// <summary>
    /// Contrato minimo de HTTP consumido pelos servicos do Core.
    /// Existe para desacoplar MsCatalogService e DriverInstallerService do HttpClient,
    /// que nao existe no net35.
    /// </summary>
    public interface IHttpTransport
    {
        /// <summary>
        /// GET e devolve o corpo como texto (UTF-8), aceitando gzip/deflate.
        /// </summary>
        Task<HttpResult> GetStringAsync(string url, CancellationToken cancellationToken);

        /// <summary>
        /// POST application/x-www-form-urlencoded (usado no DownloadDialog.aspx do catalogo).
        /// </summary>
        Task<HttpResult> PostFormAsync(string url, string formBody, CancellationToken cancellationToken);

        /// <summary>
        /// Baixa direto para disco, reportando progresso 0-100 quando o servidor informa
        /// Content-Length. Retorna o caminho gravado.
        /// </summary>
        Task<string> DownloadFileAsync(string url, string targetPath, Action<int> progress, CancellationToken cancellationToken);

        /// <summary>Nome do transporte para log/diagnostico (ex.: "SChannel", "BouncyCastle").</summary>
        string Name { get; }
    }
}
