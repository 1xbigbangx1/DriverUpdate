using System;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading.Tasks;
using DriverUpdate.Core.Compat;

namespace DriverUpdate.Core.Services.Http
{
    /// <summary>
    /// Sonda em runtime se o Schannel do SO consegue negociar TLS 1.2 com o catalogo.
    /// Windows 7 RTM (sem SP1) e Windows 7 SP1 sem KB3140245 falham aqui.
    /// </summary>
    public static class TlsCapabilityDetector
    {
        private const string ProbeHost = "catalog.update.microsoft.com";
        private const int ProbePort = 443;
        private const int ProbeTimeoutMs = 15000;

        /// <summary>
        /// Valor de SslProtocols.Tls12 (3072). O enum do .NET 3.5 so declara Ssl2/Ssl3/Tls,
        /// entao o cast e obrigatorio para compilar nos dois alvos.
        /// </summary>
        internal const int Tls12ProtocolValue = 3072;

        private static readonly object SyncRoot = new object();
        private static bool? _canUseSchannel;
        private static string _diagnostics;

        /// <summary>
        /// Resultado do ultimo diagnostico, util para log e para a UI.
        /// </summary>
        public static string Diagnostics
        {
            get
            {
                lock (SyncRoot)
                {
                    return _diagnostics;
                }
            }
        }

        /// <summary>
        /// True quando o SslStream do runtime negocia TLS 1.2 com o catalogo.
        /// O resultado e cacheado: a sonda custa um handshake de rede.
        /// </summary>
        public static bool CanUseSchannel()
        {
            lock (SyncRoot)
            {
                if (_canUseSchannel.HasValue)
                {
                    return _canUseSchannel.Value;
                }
            }

            bool result = Probe();

            lock (SyncRoot)
            {
                _canUseSchannel = result;
            }

            return result;
        }

        /// <summary>
        /// Forca nova sondagem (usado apenas em testes).
        /// </summary>
        public static void Reset()
        {
            lock (SyncRoot)
            {
                _canUseSchannel = null;
                _diagnostics = null;
            }
        }

        private static bool Probe()
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using (var client = new TcpClient())
                {
                    Task connectTask = CompatNet.ConnectAsync(client, ProbeHost, ProbePort);
                    if (!connectTask.Wait(ProbeTimeoutMs))
                    {
                        _diagnostics = "TLS probe: timeout ao conectar em " + ProbeHost;
                        return false;
                    }

                    using (var ssl = new SslStream(client.GetStream(), false, delegate { return true; }))
                    {
                        ssl.AuthenticateAsClient(ProbeHost, null, (SslProtocols)Tls12ProtocolValue, false);

                        sw.Stop();
                        _diagnostics = string.Format(
                            "TLS probe: OK via Schannel ({0} ms, protocolo={1})",
                            sw.ElapsedMilliseconds,
                            ssl.SslProtocol);
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                sw.Stop();
                _diagnostics = string.Format(
                    "TLS probe: Schannel indisponivel para TLS 1.2 ({0}: {1}) — usando fallback gerenciado",
                    ex.GetType().Name,
                    ex.Message);
                return false;
            }
        }
    }
}
