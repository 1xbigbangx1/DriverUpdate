using System;
using System.Diagnostics;

namespace DriverUpdate.Core.Services.Http
{
    /// <summary>
    /// Escolhe o transporte HTTP em tempo de execucao.
    ///
    /// Regra: se o Schannel do SO negocia TLS 1.2 com o catalogo, usa o transporte
    /// nativo (comportamento historico, zero regressao em Win7 SP1+/8/10/11).
    /// Caso contrario — Windows 7 RTM sem SP1 ou Win7 SP1 sem KB3140245 — desvia
    /// para o transporte gerenciado em BouncyCastle, que faz o handshake em espaco
    /// de usuario e nao depende de nenhuma atualizacao do sistema.
    ///
    /// A escolha e cacheada: a sonda custa um handshake.
    /// </summary>
    public static class HttpTransportFactory
    {
        private static readonly object SyncRoot = new object();
        private static IHttpTransport _transport;

        /// <summary>
        /// Transporte compartilhado da aplicacao. Seguro para uso concorrente.
        /// </summary>
        public static IHttpTransport Shared
        {
            get
            {
                lock (SyncRoot)
                {
                    if (_transport == null)
                    {
                        _transport = Create();
                    }

                    return _transport;
                }
            }
        }

        /// <summary>
        /// True quando o transporte ativo e o fallback gerenciado.
        /// </summary>
        public static bool IsUsingManagedFallback
        {
            get
            {
                IHttpTransport current = Shared;
                return current != null && current.Name.IndexOf("BouncyCastle", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        /// <summary>
        /// Descricao para log/UI: qual transporte e por que.
        /// </summary>
        public static string DescribeSelection()
        {
            IHttpTransport current = Shared;
            return string.Format(
                "Transporte HTTP: {0} | {1}",
                current == null ? "indisponivel" : current.Name,
                TlsCapabilityDetector.Diagnostics ?? "sonda TLS nao executada");
        }

        /// <summary>
        /// Cria uma nova instancia. Publico para testes e para cenarios que precisam
        /// de um transporte isolado (ex.: download longo com timeout proprio).
        /// </summary>
        public static IHttpTransport Create()
        {
            bool schannelOk = false;
            try
            {
                schannelOk = TlsCapabilityDetector.CanUseSchannel();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[HttpTransportFactory] Sonda TLS falhou: " + ex.Message);
            }

            if (schannelOk)
            {
                try
                {
                    return CreateNativeTransport();
                }
                catch (Exception ex)
                {
                    // Se o transporte nativo nao puder ser construido, o fallback ainda salva a sessao.
                    Debug.WriteLine("[HttpTransportFactory] Transporte nativo indisponivel: " + ex.Message);
                }
            }

            return new BouncyCastleTransport();
        }

        /// <summary>
        /// Recria o transporte compartilhado apos uma falha de TLS em producao.
        /// Chamado quando uma requisicao falha com erro de protocolo mesmo apos a
        /// sonda ter aprovado o Schannel (ex.: politica de grupo alterada em runtime).
        /// </summary>
        public static IHttpTransport ForceManagedFallback(string reason)
        {
            Debug.WriteLine("[HttpTransportFactory] Forcando fallback gerenciado: " + reason);

            lock (SyncRoot)
            {
                TlsCapabilityDetector.Reset();
                _transport = new BouncyCastleTransport();
                return _transport;
            }
        }

        /// <summary>
        /// Descarta a instancia compartilhada (usado em testes).
        /// </summary>
        public static void Reset()
        {
            lock (SyncRoot)
            {
                var disposable = _transport as IDisposable;
                if (disposable != null)
                {
                    try { disposable.Dispose(); } catch { }
                }

                _transport = null;
                TlsCapabilityDetector.Reset();
            }
        }

        private static IHttpTransport CreateNativeTransport()
        {
#if NET35
            return new HttpWebRequestTransport();
#else
            return new HttpClientTransport();
#endif
        }
    }
}
