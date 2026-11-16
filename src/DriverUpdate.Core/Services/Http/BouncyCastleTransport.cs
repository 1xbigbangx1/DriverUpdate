using System;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DriverUpdate.Core.Compat;
using Org.BouncyCastle.Crypto.Tls;
using Org.BouncyCastle.Security;

namespace DriverUpdate.Core.Services.Http
{
    /// <summary>
    /// Transporte HTTP que nao depende do SChannel do Windows.
    ///
    /// Usado como fallback quando <see cref="TlsCapabilityDetector"/> indica que o sistema
    /// nao negocia TLS 1.2 (Windows 7 sem SP1 / sem KB3140245), e tambem sempre que o
    /// transporte nativo falhar por erro de protocolo SSL/TLS.
    ///
    /// Mesmo binario nos dois alvos de compilacao: o pacote BouncyCastle 1.8.9 expoe um
    /// unico assembly sem TFM especifico, o que permite manter um caminho so e testar
    /// exatamente o que roda no Windows 7.
    ///
    /// HTTP/1.1 feito a mao: sem keep-alive (Connection: close), sem pipelining. O ganho
    /// de desempenho de reuso nao justifica o custo de um pool proprio aqui, ainda mais
    /// porque o catalogo ja e throttled por pacing.
    /// </summary>
    internal sealed class BouncyCastleTransport : IHttpTransport
    {
        private const string UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) " +
            "Chrome/122.0.0.0 Safari/537.36";

        private const int DefaultConnectTimeoutMs = 45000;

        public string Name
        {
            get { return "BouncyCastle/TLS1.2"; }
        }

        public Task<HttpResult> GetStringAsync(string url, CancellationToken cancellationToken)
        {
            return CompatTask.Run(
                () => ExecuteGet(url, DefaultConnectTimeoutMs, cancellationToken));
        }

        public Task<HttpResult> PostFormAsync(string url, string formBody, CancellationToken cancellationToken)
        {
            return CompatTask.Run(
                () => ExecutePostForm(url, formBody, DefaultConnectTimeoutMs, cancellationToken));
        }

        public Task<string> DownloadFileAsync(
            string url,
            string targetPath,
            Action<int> progress,
            CancellationToken cancellationToken)
        {
            return CompatTask.Run(() =>
            {
                Uri uri = ParseUri(url);
                using (TlsConnection connection = OpenConnection(uri, DefaultConnectTimeoutMs, cancellationToken))
                {
                    WriteRequest(connection.Stream,
                        "GET " + BuildRequestTarget(uri) + " HTTP/1.1\r\n" +
                        BuildCommonHeaders(uri) + "\r\n");

                    HttpResponseHead head = HttpMessageReader.ReadResponseHead(connection.Stream);

                    if (!head.IsSuccess)
                    {
                        throw new InvalidOperationException(string.Format(
                            CultureInfo.InvariantCulture,
                            "Download falhou: HTTP {0} {1}",
                            head.StatusCode,
                            head.ReasonPhrase));
                    }

                    string directory = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    // Streaming direto para disco: os .cab de driver passam de 100 MB.
                    using (var fileStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        HttpMessageReader.ReadBodyTo(connection.Stream, head, fileStream, progress);
                    }

                    return targetPath;
                }
            }, cancellationToken);
        }

        private HttpResult ExecuteGet(string url, int timeoutMs, CancellationToken cancellationToken)
        {
            Uri uri = ParseUri(url);

            using (TlsConnection connection = OpenConnection(uri, timeoutMs, cancellationToken))
            {
                WriteRequest(connection.Stream,
                    "GET " + BuildRequestTarget(uri) + " HTTP/1.1\r\n" +
                    BuildCommonHeaders(uri) + "\r\n");

                HttpResponseData response = HttpMessageReader.ReadResponse(connection.Stream);
                return ToResult(response);
            }
        }

        private HttpResult ExecutePostForm(string url, string formBody, int timeoutMs, CancellationToken cancellationToken)
        {
            Uri uri = ParseUri(url);
            byte[] payload = Encoding.UTF8.GetBytes(formBody ?? string.Empty);

            using (TlsConnection connection = OpenConnection(uri, timeoutMs, cancellationToken))
            {
                WriteRequest(connection.Stream,
                    "POST " + BuildRequestTarget(uri) + " HTTP/1.1\r\n" +
                    BuildCommonHeaders(uri) +
                    "Content-Type: application/x-www-form-urlencoded\r\n" +
                    "Content-Length: " + payload.Length.ToString(CultureInfo.InvariantCulture) + "\r\n" +
                    "\r\n");

                connection.Stream.Write(payload, 0, payload.Length);
                connection.Stream.Flush();

                HttpResponseData response = HttpMessageReader.ReadResponse(connection.Stream);
                return ToResult(response);
            }
        }

        private static HttpResult ToResult(HttpResponseData response)
        {
            string contentType = null;
            response.Headers.TryGetValue("Content-Type", out contentType);

            return HttpResult.FromBody(
                response.StatusCode,
                response.BodyAsString(),
                contentType,
                response.Body);
        }

        private static Uri ParseUri(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                throw new ArgumentNullException("url");
            }

            var uri = new Uri(url, UriKind.Absolute);
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException(
                    "Transporte gerenciado atende apenas https. Url recebida: " + url);
            }

            return uri;
        }

        private static string BuildRequestTarget(Uri uri)
        {
            string path = string.IsNullOrEmpty(uri.PathAndQuery) ? "/" : uri.PathAndQuery;
            return path;
        }

        private static string BuildCommonHeaders(Uri uri)
        {
            return
                "Host: " + uri.Host + "\r\n" +
                "User-Agent: " + UserAgent + "\r\n" +
                "Accept: text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8\r\n" +
                "Accept-Language: pt-BR,pt;q=0.9,en;q=0.8\r\n" +
                "Accept-Encoding: gzip, deflate\r\n" +
                "Connection: close\r\n";
        }

        private static void WriteRequest(Stream stream, string headerBlock)
        {
            byte[] header = Encoding.ASCII.GetBytes(headerBlock);
            stream.Write(header, 0, header.Length);
            stream.Flush();
        }

        private static TlsConnection OpenConnection(Uri uri, int timeoutMs, CancellationToken cancellationToken)
        {
            var client = new TcpClient();
            try
            {
                client.NoDelay = true;
                client.SendTimeout = timeoutMs;
                client.ReceiveTimeout = timeoutMs;

                using (cancellationToken.Register(() => SafeClose(client)))
                {
                    Task connectTask = CompatNet.ConnectAsync(client, uri.Host, uri.Port);

                    if (!connectTask.Wait(timeoutMs, cancellationToken))
                    {
                        throw new TimeoutException(string.Format(
                            CultureInfo.InvariantCulture,
                            "Timeout de {0} ms ao conectar em {1}:{2}",
                            timeoutMs,
                            uri.Host,
                            uri.Port));
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();

                client.ReceiveTimeout = timeoutMs;
                Stream networkStream = client.GetStream();
                var protocol = new TlsClientProtocol(networkStream, new SecureRandom());

                var tlsClient = new ManagedTlsClient(uri.Host);
                protocol.Connect(tlsClient);

                return new TlsConnection(client, protocol);
            }
            catch (Exception)
            {
                SafeClose(client);
                throw;
            }
        }

        private static void SafeClose(TcpClient client)
        {
            try
            {
                client.Close();
            }
            catch (Exception)
            {
                // Fechamento best-effort durante cancelamento.
            }
        }

        /// <summary>
        /// Par socket + protocolo TLS. O fechamento do protocolo precisa acontecer antes
        /// do socket, senao o BouncyCastle acusa queda prematura de conexao.
        /// </summary>
        private sealed class TlsConnection : IDisposable
        {
            private readonly TcpClient _client;
            private readonly TlsClientProtocol _protocol;
            private readonly Stream _stream;

            internal TlsConnection(TcpClient client, TlsClientProtocol protocol)
            {
                _client = client;
                _protocol = protocol;
                _stream = protocol.Stream;
            }

            internal Stream Stream
            {
                get { return _stream; }
            }

            public void Dispose()
            {
                try
                {
                    _protocol.Close();
                }
                catch (TlsNoCloseNotifyException)
                {
                    // Esperado: catalog.update.microsoft.com nao envia close_notify.
                }
                catch (Exception)
                {
                    // O corpo ja foi lido; falha ao fechar nao invalida o resultado.
                }

                SafeClose(_client);
            }
        }
    }
}
