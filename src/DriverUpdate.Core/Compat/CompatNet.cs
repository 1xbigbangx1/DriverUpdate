using System;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace DriverUpdate.Core.Compat
{
    /// <summary>
    /// Shims de rede ausentes no net35. TcpClient.ConnectAsync(string, int) so aparece
    /// no .NET 4.5; no net35 o equivalente e BeginConnect/EndConnect.
    /// </summary>
    public static class CompatNet
    {
        public static Task ConnectAsync(TcpClient client, string host, int port)
        {
            if (client == null) throw new ArgumentNullException("client");

#if NET35
            var tcs = new TaskCompletionSource<bool>();

            try
            {
                client.BeginConnect(host, port, delegate(IAsyncResult ar)
                {
                    try
                    {
                        client.EndConnect(ar);
                        tcs.SetResult(true);
                    }
                    catch (Exception ex)
                    {
                        tcs.SetException(ex);
                    }
                }, null);
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }

            return tcs.Task;
#else
            return client.ConnectAsync(host, port);
#endif
        }
    }
}
