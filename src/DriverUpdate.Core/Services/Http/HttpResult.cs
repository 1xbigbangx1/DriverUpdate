using System;

namespace DriverUpdate.Core.Services.Http
{
    /// <summary>
    /// Resposta HTTP normalizada, independente do transporte usado (Schannel/HttpClient
    /// no net48, SslStream ou BouncyCastle no net35).
    /// </summary>
    public sealed class HttpResult
    {
        public HttpResult(int statusCode, string body, byte[] rawBytes, string contentType)
        {
            StatusCode = statusCode;
            Body = body ?? string.Empty;
            RawBytes = rawBytes ?? new byte[0];
            ContentType = contentType ?? string.Empty;
        }

        public int StatusCode { get; private set; }

        public string Body { get; private set; }

        public byte[] RawBytes { get; private set; }

        public string ContentType { get; private set; }

        public bool IsSuccess
        {
            get { return StatusCode >= 200 && StatusCode < 300; }
        }

        public static HttpResult FromBody(int statusCode, string body, string contentType)
        {
            return new HttpResult(statusCode, body, null, contentType);
        }

        public static HttpResult FromBody(int statusCode, string body, string contentType, byte[] rawBytes)
        {
            return new HttpResult(statusCode, body, rawBytes, contentType);
        }
    }
}
