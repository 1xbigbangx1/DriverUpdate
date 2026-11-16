#if !NET35
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DriverUpdate.Core.Services.Http
{
    /// <summary>
    /// Transporte do net48: HttpClient + Schannel nativo. E o caminho historico do app,
    /// mantido sem alteracao de comportamento para Windows 7 SP1 / 8 / 10 / 11.
    /// </summary>
    public sealed class HttpClientTransport : IHttpTransport, IDisposable
    {
        private const string UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36";

        private readonly HttpClient _client;
        private bool _disposed;

        public HttpClientTransport()
        {
            // TLS 1.2 explicito: no Win7 SP1 sem o KB3140245 o enum Tls12 existe mas o
            // Schannel nao negocia — nesse caso o TlsCapabilityDetector desvia para o
            // transporte BouncyCastle antes de qualquer requisicao real.
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch (NotSupportedException)
            {
                // Runtime sem suporte ao enum: mantem o default.
            }

            ServicePointManager.DefaultConnectionLimit = 20;

            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                UseCookies = false,
                AllowAutoRedirect = true
            };

            _client = new HttpClient(handler)
            {
                // Invariante do projeto: nunca abaixo de 45s.
                Timeout = TimeSpan.FromSeconds(45)
            };

            _client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
            _client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            _client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "pt-BR,pt;q=0.9,en;q=0.8");
        }

        public string Name
        {
            get { return "SChannel/HttpClient"; }
        }

        public async Task<HttpResult> GetStringAsync(string url, CancellationToken cancellationToken)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.ConnectionClose = true; // evita sockets zumbis apos longos periodos ociosos

                using (var response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false))
                {
                    string body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    string contentType = response.Content != null && response.Content.Headers.ContentType != null
                        ? response.Content.Headers.ContentType.ToString()
                        : string.Empty;

                    return HttpResult.FromBody((int)response.StatusCode, body, contentType);
                }
            }
        }

        public async Task<HttpResult> PostFormAsync(string url, string formBody, CancellationToken cancellationToken)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Post, url))
            {
                request.Headers.ConnectionClose = true;
                request.Content = new StringContent(formBody ?? string.Empty, Encoding.UTF8);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");

                using (var response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false))
                {
                    string body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    string contentType = response.Content != null && response.Content.Headers.ContentType != null
                        ? response.Content.Headers.ContentType.ToString()
                        : string.Empty;

                    return HttpResult.FromBody((int)response.StatusCode, body, contentType);
                }
            }
        }

        public async Task<string> DownloadFileAsync(string url, string targetPath, Action<int> progress, CancellationToken cancellationToken)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.ConnectionClose = true;

                using (var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    long? totalBytes = response.Content.Headers.ContentLength;

                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var fileStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buffer = new byte[81920];
                        long totalRead = 0;
                        int bytesRead;

                        while ((bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                        {
                            await fileStream.WriteAsync(buffer, 0, bytesRead, cancellationToken).ConfigureAwait(false);
                            totalRead += bytesRead;

                            if (progress != null && totalBytes.HasValue && totalBytes.Value > 0)
                            {
                                progress((int)((totalRead * 100) / totalBytes.Value));
                            }
                        }
                    }
                }
            }

            return targetPath;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _client.Dispose(); } catch { }
        }
    }
}
#endif
