using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DriverUpdate.Core.Compat
{
    /// <summary>
    /// Extensoes de stream que faltam no net35 (adicionadas no .NET 4.0/4.5) e que
    /// sao usadas pelo transporte HTTP e pelo download de .cab.
    /// </summary>
    public static class StreamCompat
    {
        /// <summary>Equivalente a Stream.CopyTo (inexistente no net35).</summary>
        public static void CopyTo(Stream source, Stream destination)
        {
            CopyTo(source, destination, 81920);
        }

        public static void CopyTo(Stream source, Stream destination, int bufferSize)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (destination == null) throw new ArgumentNullException("destination");
            if (bufferSize <= 0) throw new ArgumentOutOfRangeException("bufferSize");

            var buffer = new byte[bufferSize];
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                destination.Write(buffer, 0, read);
            }
        }

        /// <summary>
        /// Copia assincronamente reportando progresso (0-100). Usado no download do .cab
        /// para alimentar a barra de progresso da UI.
        /// </summary>
        public static async Task CopyToAsync(
            Stream source,
            Stream destination,
            Action<int> progress,
            long totalBytes,
            CancellationToken cancellationToken)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (destination == null) throw new ArgumentNullException("destination");

            const int bufferSize = 81920;
            var buffer = new byte[bufferSize];
            long copied = 0;
            int lastReported = -1;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int read = await ReadAsync(source, buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                if (read <= 0) break;

                await WriteAsync(destination, buffer, 0, read, cancellationToken).ConfigureAwait(false);
                copied += read;

                if (progress != null && totalBytes > 0)
                {
                    int pct = (int)Math.Min(100L, copied * 100L / totalBytes);
                    if (pct != lastReported)
                    {
                        lastReported = pct;
                        progress(pct);
                    }
                }
            }

            if (progress != null && totalBytes > 0 && lastReported != 100)
            {
                progress(100);
            }
        }

        /// <summary>ReadAsync existe no net48 mas nao no net35.</summary>
        public static Task<int> ReadAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
#if NET35
            if (cancellationToken.IsCancellationRequested)
            {
                return CompatTask.FromCanceled<int>(cancellationToken);
            }

            return CompatTask.Run(() => stream.Read(buffer, offset, count));
#else
            return stream.ReadAsync(buffer, offset, count, cancellationToken);
#endif
        }

        /// <summary>WriteAsync existe no net48 mas nao no net35.</summary>
        public static Task WriteAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
#if NET35
            if (cancellationToken.IsCancellationRequested)
            {
                return CompatTask.FromCanceled(cancellationToken);
            }

            return CompatTask.Run(() => stream.Write(buffer, 0, count));
#else
            return stream.WriteAsync(buffer, offset, count, cancellationToken);
#endif
        }

        /// <summary>Le todo o conteudo restante do stream como bytes.</summary>
        public static byte[] ReadAllBytes(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            using (var buffer = new MemoryStream())
            {
                CopyTo(stream, buffer);
                return buffer.ToArray();
            }
        }
    }
}
