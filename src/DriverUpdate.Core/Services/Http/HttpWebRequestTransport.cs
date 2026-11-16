#if NET35
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DriverUpdate.Core.Services.Http
{
    /// <summary>
    /// Transporte nativo do net35 usando HttpWebRequest + Schannel.
    ///
    /// Só é escolhido quando a sonda <see cref="TlsCapabilityDetector"/> confirma que o
    /// SChannel do SO negocia TLS 1.2 (Windows 7 SP1 atualizado, Win8/8.1/10/11). Nesse
    /// caso ele é preferível ao BouncyCastle porque reaproveita a pilha do sistema e é
    /// mais rápido.
    ///
    /// Detalhe obrigatório: o enum <c>SecurityProtocolType</c> do .NET 3.5 não conhece
    /// Tls12, mas o valor numérico 3072 é aceito pelo runtime — é o truque clássico para
    /// habilitar TLS 1.2 em .NET 3.5 no Windows 7 SP1.
    /// </summary>
    public sealed class HttpWebRequestTransport : IHttpTransport
    {
        private const string UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36";

        private const int RequestTimeoutMs = 45000;
        private const int CopyBufferSize = 81920;

        // 3072 = SecurityProtocolType.Tls12 (enum só existe a partir do .NET 4.5).
        private const int Tls12ProtocolValue = 3072;

        private static int _protocolState;

        public HttpWebRequestTransport()
        {
            EnsureProtocolNegotiation();
        }

        public string Name
        {
            get { return "SChannel/HttpWebRequest"; }
        }

        /// <summary>
        /// Liga TLS 1.2 sem desligar o que o runtime já usava. Idempotente.
        /// </summary>
        private static void EnsureProtocolNegotiation()
        {
            if (Interlocked.Exchange(ref _protocolState, 1) == 1)
            {
                return;
            }

            try
            {
                object current = ServicePointManager.SecurityProtocol;
                int value = (int)current | Tls12ProtocolValue;
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)value;
            }
            catch (Exception)
            {
                // Runtime antigo que rejeita o valor: a sonda já teria barrado este caminho.
            }

            ServicePointManager.Expect100Continue = false;
        }

        public Task<HttpResult> GetStringAsync(string url, CancellationToken cancellationToken)
        {
            return TaskEx.Run(() => ExecuteString(url, null, cancellationToken), cancellationToken);
        }

        public Task<HttpResult> PostFormAsync(string url, string formBody, CancellationToken cancellationToken)
        {
            return TaskEx.Run(() => ExecuteString(url, formBody ?? string.Empty, cancellationToken), cancellationToken);
        }

        public Task<string> DownloadFileAsync(string url, string targetPath, Action<int> progress, CancellationToken cancellationToken)
        {
            return TaskEx.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                HttpWebRequest request = CreateRequest(url, null);
                using (WebResponse response = request.GetResponse())
                using (Stream stream = response.GetResponseStream())
                using (var fileStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    long totalBytes = response.ContentLength;
                    long totalRead = 0;
                    var buffer = new byte[CopyBufferSize];
                    int bytesRead;

                    while ((bytesRead = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        fileStream.Write(buffer, 0, bytesRead);
                        totalRead += bytesRead;

                        if (progress != null && totalBytes > 0)
                        {
                            progress((int)((totalRead * 100) / totalBytes));
                        }
                    }
                }

                if (progress != null)
                {
                    progress(100);
                }

                return targetPath;
            }, cancellationToken);
        }

        private static HttpResult ExecuteString(string url, string formBody, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            HttpWebRequest request = CreateRequest(url, formBody);

            using (WebResponse response = request.GetResponse())
            using (Stream stream = response.GetResponseStream())
            {
                byte[] raw = Compat.StreamCompat.ReadAllBytes(stream);
                Encoding encoding = ResolveEncoding(response);
                string body = encoding.GetString(raw, 0, raw.Length);

                var httpResponse = response as HttpWebResponse;
                int status = httpResponse == null ? 200 : (int)httpResponse.StatusCode;
                string contentType = response.ContentType ?? string.Empty;

                return HttpResult.FromBody(status, body, contentType, raw);
            }
        }

        private static HttpWebRequest CreateRequest(string url, string formBody)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = formBody == null ? "GET" : "POST";
            request.UserAgent = UserAgent;
            request.Accept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";
            request.Headers["Accept-Language"] = "pt-BR,pt;q=0.9,en;q=0.8";
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.AllowAutoRedirect = true;
            request.Timeout = RequestTimeoutMs;
            request.ReadWriteTimeout = RequestTimeoutMs;
            request.KeepAlive = false; // Connection: close — evita sockets zumbis
            request.Proxy = null;

            if (formBody != null)
            {
                byte[] payload = Encoding.UTF8.GetBytes(formBody);
                request.ContentType = "application/x-www-form-urlencoded";
                request.ContentLength = payload.Length;
                request.Expect = string.Empty;

                using (Stream requestStream = request.GetRequestStream())
                {
                    requestStream.Write(payload, 0, payload.Length);
                }
            }

            return request;
        }

        private static Encoding ResolveEncoding(WebResponse response)
        {
            string contentType = response == null ? null : response.ContentType;
            if (string.IsNullOrEmpty(contentType))
            {
                return Encoding.UTF8;
            }

            int idx = contentType.IndexOf("charset=", StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return Encoding.UTF8;
            }

            string name = contentType.Substring(idx + 8).Trim().Trim('"', '\'');
            int semi = name.IndexOf(';');
            if (semi >= 0)
            {
                name = name.Substring(0, semi).Trim();
            }

            try
            {
                return Encoding.GetEncoding(name);
            }
            catch (Exception)
            {
                return Encoding.UTF8;
            }
        }
    }
}
#endif
