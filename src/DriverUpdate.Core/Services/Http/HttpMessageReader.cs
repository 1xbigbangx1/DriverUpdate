using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DriverUpdate.Core.Services.Http
{
    /// <summary>
    /// Resposta HTTP/1.1 ja decodificada (status + cabecalhos + corpo descomprimido).
    /// </summary>
    internal sealed class HttpResponseData
    {
        internal int StatusCode { get; private set; }
        internal string ReasonPhrase { get; private set; }
        internal Dictionary<string, string> Headers { get; private set; }
        internal byte[] Body { get; private set; }

        internal HttpResponseData(int statusCode, string reasonPhrase, Dictionary<string, string> headers, byte[] body)
        {
            StatusCode = statusCode;
            ReasonPhrase = reasonPhrase ?? string.Empty;
            Headers = headers ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Body = body ?? new byte[0];
        }

        internal string BodyAsString()
        {
            return BodyAsString(null);
        }

        internal string BodyAsString(Encoding fallbackEncoding)
        {
            Encoding encoding = ResolveEncoding(fallbackEncoding);
            int offset = HasUtf8Bom(Body) ? 3 : 0;
            return encoding.GetString(Body, offset, Body.Length - offset);
        }

        private Encoding ResolveEncoding(Encoding fallback)
        {
            string contentType;
            if (!Headers.TryGetValue("Content-Type", out contentType) || string.IsNullOrEmpty(contentType))
            {
                return fallback ?? Encoding.UTF8;
            }

            int idx = contentType.IndexOf("charset=", StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return fallback ?? Encoding.UTF8;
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
                return fallback ?? Encoding.UTF8;
            }
        }

        private static bool HasUtf8Bom(byte[] data)
        {
            return data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF;
        }
    }

    /// <summary>
    /// Cabecalho logico de uma resposta HTTP: status, headers e o enquadramento do
    /// corpo (Content-Length, chunked ou EOF). Existe separado do corpo para permitir
    /// baixar arquivos grandes direto para disco, sem passar por um byte[] em memoria.
    /// </summary>
    internal sealed class HttpResponseHead
    {
        internal HttpResponseHead(int statusCode, string reasonPhrase, Dictionary<string, string> headers,
            bool isChunked, long bodyLength, string contentEncoding)
        {
            StatusCode = statusCode;
            ReasonPhrase = reasonPhrase ?? string.Empty;
            Headers = headers ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IsChunked = isChunked;
            BodyLength = bodyLength;
            ContentEncoding = contentEncoding ?? string.Empty;
        }

        internal int StatusCode { get; private set; }
        internal string ReasonPhrase { get; private set; }
        internal Dictionary<string, string> Headers { get; private set; }
        internal bool IsChunked { get; private set; }

        /// <summary>Tamanho declarado do corpo, ou -1 quando desconhecido.</summary>
        internal long BodyLength { get; private set; }

        internal string ContentEncoding { get; private set; }

        internal bool IsSuccess
        {
            get { return StatusCode >= 200 && StatusCode <= 299; }
        }
    }

    /// <summary>
    /// Leitor de respostas HTTP/1.1 sobre um <see cref="Stream"/> ja estabelecido.
    /// Escrito a mao porque <c>HttpClient</c>/<c>HttpWebRequest</c> nao existem no
    /// .NET 3.5 de forma utilizavel neste cenario, e o corpo do fallback precisa
    /// continuar funcionando igual nos dois alvos.
    ///
    /// Suporta: Content-Length, chunked (inclusive trailers), conexao fechada (EOF),
    /// 100-continue intermediario e descompressao gzip/deflate.
    /// </summary>
    internal static class HttpMessageReader
    {
        private const int MaxLineLength = 16384;
        private const int MaxHeaderCount = 200;

        internal static HttpResponseData ReadResponse(Stream stream)
        {
            HttpResponseHead head = ReadResponseHead(stream);
            byte[] body = ReadBodyBytes(stream, head);
            body = Decompress(body, head.Headers);
            return new HttpResponseData(head.StatusCode, head.ReasonPhrase, head.Headers, body);
        }

        /// <summary>
        /// Le status e cabecalhos (descartando respostas 1xx provisorias).
        /// </summary>
        internal static HttpResponseHead ReadResponseHead(Stream stream)
        {
            if (stream == null)
            {
                throw new ArgumentNullException("stream");
            }

            while (true)
            {
                string statusLine = ReadLine(stream);
                if (statusLine == null)
                {
                    throw new IOException("Conexao encerrada antes da linha de status HTTP.");
                }

                if (statusLine.Length == 0)
                {
                    continue;
                }

                int statusCode;
                string reason;
                ParseStatusLine(statusLine, out statusCode, out reason);

                Dictionary<string, string> headers = ReadHeaders(stream);

                // 1xx sao provisorios: o corpo real vem na resposta seguinte.
                if (statusCode >= 100 && statusCode < 200)
                {
                    continue;
                }

                return new HttpResponseHead(
                    statusCode,
                    reason,
                    headers,
                    IsChunked(headers),
                    ParseContentLength(headers),
                    GetHeader(headers, "Content-Encoding"));
            }
        }

        /// <summary>
        /// Baixa o corpo direto em <paramref name="destination"/> (arquivo em disco),
        /// sem materializar o conteudo inteiro em memoria. Usado nos .cab de driver,
        /// que passam facilmente de 100 MB. Retorna os bytes gravados.
        /// </summary>
        internal static long ReadBodyTo(Stream stream, HttpResponseHead head, Stream destination, Action<int> progress)
        {
            if (head == null)
            {
                throw new ArgumentNullException("head");
            }

            if (destination == null)
            {
                throw new ArgumentNullException("destination");
            }

            string encoding = (head.ContentEncoding ?? string.Empty).Trim().ToLowerInvariant();

            if (encoding == "gzip")
            {
                // GZipStream consome o membro gzip inteiro e para no seu fim.
                long unzipped;
                using (var gzip = new GZipStream(stream, CompressionMode.Decompress))
                {
                    unzipped = CopyFramed(gzip, -1, false, destination, null);
                }

                ReportProgress(progress, 100);
                return unzipped;
            }

            if (encoding == "deflate")
            {
                // zlib vs raw e ambiguo: resolve em memoria (cabs quase nunca vem assim).
                byte[] inflated = InflateDeflate(ReadBodyBytes(stream, head));
                destination.Write(inflated, 0, inflated.Length);
                ReportProgress(progress, 100);
                return inflated.Length;
            }

            long total = CopyFramed(stream, head.BodyLength, head.IsChunked, destination, progress);
            ReportProgress(progress, 100);
            return total;
        }

        private static void ParseStatusLine(string line, out int statusCode, out string reasonPhrase)
        {
            // HTTP/1.1 200 OK
            if (!line.StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Linha de status HTTP invalida: " + line);
            }

            int firstSpace = line.IndexOf(' ');
            if (firstSpace < 0)
            {
                throw new IOException("Linha de status HTTP sem codigo: " + line);
            }

            int secondSpace = line.IndexOf(' ', firstSpace + 1);
            string codeText = secondSpace < 0
                ? line.Substring(firstSpace + 1)
                : line.Substring(firstSpace + 1, secondSpace - firstSpace - 1);

            if (!int.TryParse(codeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out statusCode))
            {
                throw new IOException("Codigo de status HTTP invalido: " + codeText);
            }

            reasonPhrase = secondSpace < 0 ? string.Empty : line.Substring(secondSpace + 1);
        }

        private static Dictionary<string, string> ReadHeaders(Stream stream)
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int count = 0;

            while (true)
            {
                string line = ReadLine(stream);
                if (line == null)
                {
                    throw new IOException("Conexao encerrada durante os cabecalhos HTTP.");
                }

                if (line.Length == 0)
                {
                    return headers;
                }

                if (++count > MaxHeaderCount)
                {
                    throw new IOException("Numero de cabecalhos HTTP acima do limite.");
                }

                int colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }

                string name = line.Substring(0, colon).Trim();
                string value = line.Substring(colon + 1).Trim();

                string existing;
                if (headers.TryGetValue(name, out existing))
                {
                    headers[name] = existing + ", " + value;
                }
                else
                {
                    headers[name] = value;
                }
            }
        }

        private static byte[] ReadBodyBytes(Stream stream, HttpResponseHead head)
        {
            if (head.IsChunked)
            {
                return ReadChunkedBody(stream);
            }

            if (head.BodyLength >= 0)
            {
                return ReadExactly(stream, (int)head.BodyLength);
            }

            // Sem tamanho declarado: le ate o fim (Connection: close).
            return ReadToEnd(stream);
        }

        private static string GetHeader(Dictionary<string, string> headers, string name)
        {
            string value;
            return headers.TryGetValue(name, out value) ? (value ?? string.Empty) : string.Empty;
        }

        private static long ParseContentLength(Dictionary<string, string> headers)
        {
            string contentLength;
            if (!headers.TryGetValue("Content-Length", out contentLength))
            {
                return -1;
            }

            long length;
            if (!long.TryParse(contentLength, NumberStyles.Integer, CultureInfo.InvariantCulture, out length) || length < 0)
            {
                throw new IOException("Content-Length invalido: " + contentLength);
            }

            return length;
        }

        internal static bool IsChunked(Dictionary<string, string> headers)
        {
            string transferEncoding;
            return headers.TryGetValue("Transfer-Encoding", out transferEncoding)
                   && transferEncoding != null
                   && transferEncoding.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void ReportProgress(Action<int> progress, int percent)
        {
            if (progress == null)
            {
                return;
            }

            try
            {
                progress(percent);
            }
            catch (Exception)
            {
                // Callback de UI nao pode derrubar o download.
            }
        }

        /// <summary>
        /// Copia o corpo respeitando o enquadramento (chunked, Content-Length ou EOF),
        /// reportando progresso percentual quando o total e conhecido.
        /// </summary>
        private static long CopyFramed(Stream stream, long expectedLength, bool chunked, Stream destination, Action<int> progress)
        {
            if (chunked)
            {
                return CopyChunkedTo(stream, destination, progress);
            }

            return CopyTo(stream, destination, expectedLength, progress);
        }

        private static long CopyChunkedTo(Stream stream, Stream destination, Action<int> progress)
        {
            long total = 0;
            var chunk = new byte[8192];

            while (true)
            {
                string sizeLine = ReadLine(stream);
                if (sizeLine == null)
                {
                    throw new IOException("Conexao encerrada no tamanho do chunk.");
                }

                int semicolon = sizeLine.IndexOf(';');
                if (semicolon >= 0)
                {
                    sizeLine = sizeLine.Substring(0, semicolon);
                }

                int size;
                if (!int.TryParse(sizeLine.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out size) || size < 0)
                {
                    throw new IOException("Tamanho de chunk invalido: " + sizeLine);
                }

                if (size == 0)
                {
                    while (true)
                    {
                        string trailer = ReadLine(stream);
                        if (trailer == null || trailer.Length == 0)
                        {
                            break;
                        }
                    }

                    return total;
                }

                int remaining = size;
                while (remaining > 0)
                {
                    int read = stream.Read(chunk, 0, Math.Min(chunk.Length, remaining));
                    if (read <= 0)
                    {
                        throw new IOException("Fim inesperado do chunk HTTP.");
                    }

                    destination.Write(chunk, 0, read);
                    remaining -= read;
                    total += read;
                }

                ReadLine(stream); // CRLF apos o chunk
            }
        }

        /// <summary>
        /// Copia ate <paramref name="expectedLength"/> bytes (ou ate o EOF quando negativo).
        /// </summary>
        private static long CopyTo(Stream source, Stream destination, long expectedLength, Action<int> progress)
        {
            var buffer = new byte[8192];
            long total = 0;

            while (expectedLength < 0 || total < expectedLength)
            {
                int want = buffer.Length;
                if (expectedLength >= 0 && expectedLength - total < want)
                {
                    want = (int)(expectedLength - total);
                }

                int read;
                try
                {
                    read = source.Read(buffer, 0, want);
                }
                catch (IOException)
                {
                    if (expectedLength < 0)
                    {
                        break;
                    }

                    throw;
                }

                if (read <= 0)
                {
                    if (expectedLength >= 0 && total < expectedLength)
                    {
                        throw new IOException("Fim inesperado do corpo HTTP.");
                    }

                    break;
                }

                destination.Write(buffer, 0, read);
                total += read;

                if (progress != null && expectedLength > 0)
                {
                    ReportProgress(progress, (int)((total * 100) / expectedLength));
                }
            }

            return total;
        }

        private static byte[] ReadChunkedBody(Stream stream)
        {
            using (var buffer = new MemoryStream())
            {
                while (true)
                {
                    string sizeLine = ReadLine(stream);
                    if (sizeLine == null)
                    {
                        throw new IOException("Conexao encerrada no tamanho do chunk.");
                    }

                    int semicolon = sizeLine.IndexOf(';');
                    if (semicolon >= 0)
                    {
                        sizeLine = sizeLine.Substring(0, semicolon);
                    }

                    int size;
                    if (!int.TryParse(sizeLine.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out size) || size < 0)
                    {
                        throw new IOException("Tamanho de chunk invalido: " + sizeLine);
                    }

                    if (size == 0)
                    {
                        // Consome eventuais trailers ate a linha vazia.
                        while (true)
                        {
                            string trailer = ReadLine(stream);
                            if (trailer == null || trailer.Length == 0)
                            {
                                break;
                            }
                        }

                        return buffer.ToArray();
                    }

                    byte[] chunk = ReadExactly(stream, size);
                    buffer.Write(chunk, 0, chunk.Length);

                    // CRLF obrigatorio apos cada chunk.
                    ReadLine(stream);
                }
            }
        }

        private static byte[] Decompress(byte[] body, Dictionary<string, string> headers)
        {
            if (body == null || body.Length == 0)
            {
                return body ?? new byte[0];
            }

            string contentEncoding;
            if (!headers.TryGetValue("Content-Encoding", out contentEncoding) || string.IsNullOrEmpty(contentEncoding))
            {
                return body;
            }

            string encoding = contentEncoding.Trim().ToLowerInvariant();

            try
            {
                if (encoding == "gzip")
                {
                    using (var input = new MemoryStream(body))
                    using (var gzip = new GZipStream(input, CompressionMode.Decompress))
                    using (var output = new MemoryStream())
                    {
                        Compat.StreamCompat.CopyTo(gzip, output);
                        return output.ToArray();
                    }
                }

                if (encoding == "deflate")
                {
                    return InflateDeflate(body);
                }
            }
            catch (Exception)
            {
                // Corpo inutil: devolve como veio para o chamador decidir.
                return body;
            }

            return body;
        }

        /// <summary>
        /// "deflate" e ambiguo na pratica: uns servidores mandam zlib (RFC), outros raw.
        /// Tenta zlib e cai para raw.
        /// </summary>
        private static byte[] InflateDeflate(byte[] body)
        {
            try
            {
                using (var input = new MemoryStream(body))
                using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    Compat.StreamCompat.CopyTo(deflate, output);
                    return output.ToArray();
                }
            }
            catch (InvalidDataException)
            {
                using (var input = new MemoryStream(body))
                using (var output = new MemoryStream())
                {
                    ZlibDecompress(input, output);
                    return output.ToArray();
                }
            }
        }

        private static void ZlibDecompress(Stream input, Stream output)
        {
            // Cabecalho zlib: CMF/FLG (2 bytes), depois blocos deflate.
            int cmf = input.ReadByte();
            int flg = input.ReadByte();
            if (cmf < 0 || flg < 0)
            {
                throw new InvalidDataException("Cabecalho zlib truncado.");
            }

            if ((cmf & 0x0F) != 8 || (((cmf << 8) | flg) % 31) != 0)
            {
                throw new InvalidDataException("Cabecalho zlib invalido.");
            }

            if ((flg & 0x20) != 0)
            {
                // FDICT presente: pula o dicionario.
                input.ReadByte();
                input.ReadByte();
                input.ReadByte();
                input.ReadByte();
            }

            using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
            {
                Compat.StreamCompat.CopyTo(deflate, output);
            }
        }

        private static byte[] ReadExactly(Stream stream, int length)
        {
            var result = new byte[length];
            int offset = 0;

            while (offset < length)
            {
                int read = stream.Read(result, offset, length - offset);
                if (read <= 0)
                {
                    throw new IOException("Fim inesperado do corpo HTTP.");
                }

                offset += read;
            }

            return result;
        }

        private static byte[] ReadToEnd(Stream stream)
        {
            using (var buffer = new MemoryStream())
            {
                var chunk = new byte[8192];
                while (true)
                {
                    int read;
                    try
                    {
                        read = stream.Read(chunk, 0, chunk.Length);
                    }
                    catch (IOException)
                    {
                        // Servidor fecha sem close_notify: corpo ja esta completo.
                        break;
                    }

                    if (read <= 0)
                    {
                        break;
                    }

                    buffer.Write(chunk, 0, read);
                }

                return buffer.ToArray();
            }
        }

        /// <summary>
        /// Le uma linha terminada em CRLF (tolerando LF puro). Retorna null no EOF.
        /// </summary>
        private static string ReadLine(Stream stream)
        {
            using (var buffer = new MemoryStream())
            {
                while (true)
                {
                    int value = stream.ReadByte();
                    if (value < 0)
                    {
                        return buffer.Length == 0 ? null : DecodeLine(buffer);
                    }

                    if (value == '\n')
                    {
                        return DecodeLine(buffer);
                    }

                    if (buffer.Length >= MaxLineLength)
                    {
                        throw new IOException("Linha HTTP acima do limite de " + MaxLineLength + " bytes.");
                    }

                    buffer.WriteByte((byte)value);
                }
            }
        }

        private static string DecodeLine(MemoryStream buffer)
        {
            byte[] data = buffer.ToArray();
            int length = data.Length;
            if (length > 0 && data[length - 1] == '\r')
            {
                length--;
            }

            return Encoding.ASCII.GetString(data, 0, length);
        }

        /// <summary>
        /// Decodifica entidades HTML basicas + numericas. Implementado a mao porque
        /// System.Net.WebUtility so existe a partir do .NET 4.0 e nao queremos arrastar
        /// System.Web para o Core.
        /// </summary>
        internal static string HtmlDecode(string value)
        {
            if (string.IsNullOrEmpty(value) || value.IndexOf('&') < 0)
            {
                return value;
            }

            var builder = new StringBuilder(value.Length);
            int i = 0;

            while (i < value.Length)
            {
                char current = value[i];
                if (current != '&')
                {
                    builder.Append(current);
                    i++;
                    continue;
                }

                int semicolon = value.IndexOf(';', i + 1);
                if (semicolon < 0 || semicolon - i > 10)
                {
                    builder.Append(current);
                    i++;
                    continue;
                }

                string entity = value.Substring(i + 1, semicolon - i - 1);
                string decoded = DecodeEntity(entity);
                if (decoded == null)
                {
                    builder.Append(current);
                    i++;
                    continue;
                }

                builder.Append(decoded);
                i = semicolon + 1;
            }

            return builder.ToString();
        }

        private static string DecodeEntity(string entity)
        {
            if (entity.Length == 0)
            {
                return null;
            }

            if (entity[0] == '#')
            {
                int code;
                bool parsed = entity.Length > 1 && (entity[1] == 'x' || entity[1] == 'X')
                    ? int.TryParse(entity.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)
                    : int.TryParse(entity.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out code);

                if (!parsed || code < 0 || code > 0xFFFF)
                {
                    return null;
                }

                return ((char)code).ToString();
            }

            switch (entity.ToLowerInvariant())
            {
                case "amp": return "&";
                case "lt": return "<";
                case "gt": return ">";
                case "quot": return "\"";
                case "apos": return "'";
                case "nbsp": return "\u00A0";
                case "reg": return "\u00AE";
                case "copy": return "\u00A9";
                case "trade": return "\u2122";
                case "deg": return "\u00B0";
                case "ndash": return "\u2013";
                case "mdash": return "\u2014";
                default: return null;
            }
        }
    }
}
