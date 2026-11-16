using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto.Tls;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using BcCertificate = Org.BouncyCastle.Crypto.Tls.Certificate;
using BcX509Certificate = Org.BouncyCastle.X509.X509Certificate;

namespace DriverUpdate.Core.Services.Http
{
    /// <summary>
    /// Cliente TLS sobre BouncyCastle usado quando o SChannel do sistema nao consegue
    /// negociar TLS 1.2 (Windows 7 sem SP1, ou sem KB3140245).
    ///
    /// Duas restricoes deliberadas:
    ///  1) Suites apenas ECDHE. A versao 1.8.9 nao tem a correcao do Marvin Attack
    ///     (CVE-2024-30171, side-channel de tempo no key exchange RSA), entao o RSA
    ///     key exchange e removido por completo do ClientHello.
    ///  2) A cadeia e validada contra as raizes embutidas em <see cref="TlsRoots"/>, com
    ///     verificacao de hostname (CN/SAN) e validade. Nao ha aceitacao cega de certificado.
    /// </summary>
    internal sealed class ManagedTlsClient : DefaultTlsClient
    {
        private readonly string _hostName;

        internal ManagedTlsClient(string hostName) : base()
        {
            _hostName = hostName;
        }

        public override ProtocolVersion ClientVersion
        {
            get { return ProtocolVersion.TLSv12; }
        }

        public override ProtocolVersion MinimumVersion
        {
            get { return ProtocolVersion.TLSv12; }
        }

        public override int[] GetCipherSuites()
        {
            return new[]
            {
                CipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
                CipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384,
                CipherSuite.TLS_ECDHE_RSA_WITH_AES_128_CBC_SHA256,
                CipherSuite.TLS_ECDHE_RSA_WITH_AES_256_CBC_SHA384,
                CipherSuite.TLS_ECDHE_RSA_WITH_AES_128_CBC_SHA,
                CipherSuite.TLS_ECDHE_RSA_WITH_AES_256_CBC_SHA
            };
        }

        public override TlsAuthentication GetAuthentication()
        {
            return new ManagedTlsAuthentication(_hostName);
        }

        private sealed class ManagedTlsAuthentication : TlsAuthentication
        {
            private readonly string _hostName;

            internal ManagedTlsAuthentication(string hostName)
            {
                _hostName = hostName;
            }

            public void NotifyServerCertificate(BcCertificate serverCertificate)
            {
                if (serverCertificate == null || serverCertificate.IsEmpty)
                {
                    throw new TlsFatalAlert(AlertDescription.bad_certificate);
                }

                X509CertificateStructure[] chain = serverCertificate.GetCertificateList();
                var parsed = new List<BcX509Certificate>(chain.Length);
                foreach (X509CertificateStructure item in chain)
                {
                    parsed.Add(new X509CertificateParser().ReadCertificate(item.GetEncoded()));
                }

                if (!CertificateValidator.Validate(_hostName, parsed))
                {
                    throw new TlsFatalAlert(AlertDescription.bad_certificate);
                }
            }

            public TlsCredentials GetClientCredentials(Org.BouncyCastle.Crypto.Tls.CertificateRequest certificateRequest)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Validacao de cadeia contra raizes embutidas. Separada para poder ser testada
    /// sem abrir socket.
    /// </summary>
    internal static class CertificateValidator
    {
        /// <summary>
        /// Constroi a cadeia ate uma das raizes embutidas e confere que o leaf cobre
        /// <paramref name="hostName"/> e esta dentro da validade.
        /// </summary>
        internal static bool Validate(string hostName, IList<BcX509Certificate> chain)
        {
            if (chain == null || chain.Count == 0 || string.IsNullOrEmpty(hostName))
            {
                return false;
            }

            if (!ValidateHostName(hostName, chain[0]))
            {
                return false;
            }

            // X509Chain so implementa IDisposable a partir do .NET 4.0; no 3.5 nao ha
            // using possivel, por isso o try/finally abaixo.
            var built = new X509Chain();
            try
            {
                built.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                built.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
                built.ChainPolicy.VerificationTime = DateTime.Now;

                foreach (BcX509Certificate item in chain)
                {
                    built.ChainPolicy.ExtraStore.Add(ToDotNet(item));
                }

                foreach (X509Certificate2 root in GetTrustedRoots())
                {
                    built.ChainPolicy.ExtraStore.Add(root);
                }

                bool constructed = built.Build(ToDotNet(chain[0]));
                if (!constructed && HasNoTrustedRoot(built))
                {
                    // O encadeamento chegou ao topo, mas a raiz nao esta no repositorio
                    // do SO (caso do Windows 7 RTM). Reancoramos na raiz embutida.
                    return ValidateAgainstEmbeddedRoot(hostName, chain);
                }

                return constructed;
            }
            finally
            {
#if !NET35
                built.Dispose();
#endif
            }
        }

        private static bool HasNoTrustedRoot(X509Chain chain)
        {
            foreach (X509ChainStatus status in chain.ChainStatus)
            {
                if (status.Status == X509ChainStatusFlags.UntrustedRoot ||
                    status.Status == X509ChainStatusFlags.PartialChain)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Caminho explicito para maquinas cujo repositorio nao tem as raizes: verifica
        /// cada elo pela assinatura e termina quando alcanca um certificado auto-assinado
        /// cujo thumbprint e o de uma raiz embutida conhecida.
        /// </summary>
        private static bool ValidateAgainstEmbeddedRoot(string hostName, IList<BcX509Certificate> chain)
        {
            var trusted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (X509Certificate2 root in GetTrustedRoots())
            {
                trusted.Add(root.Thumbprint);
            }

            var bySubject = new Dictionary<string, BcX509Certificate>(StringComparer.OrdinalIgnoreCase);
            foreach (BcX509Certificate item in chain)
            {
                string key = item.SubjectDN.ToString();
                if (!bySubject.ContainsKey(key))
                {
                    bySubject.Add(key, item);
                }
            }

            foreach (X509Certificate2 root in GetTrustedRoots())
            {
                string key = root.Subject;
                if (!bySubject.ContainsKey(key))
                {
                    bySubject.Add(key, new X509CertificateParser().ReadCertificate(root.RawData));
                }
            }

            BcX509Certificate current = chain[0];
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            while (visited.Count <= bySubject.Count)
            {
                string thumb = ToDotNet(current).Thumbprint;
                if (trusted.Contains(thumb))
                {
                    return ValidateHostName(hostName, chain[0]);
                }

                string issuerKey = current.IssuerDN.ToString();
                if (!visited.Add(issuerKey))
                {
                    return false;
                }

                BcX509Certificate issuer;
                if (!bySubject.TryGetValue(issuerKey, out issuer))
                {
                    return false;
                }

                try
                {
                    current.Verify(issuer.GetPublicKey());
                }
                catch (Exception)
                {
                    return false;
                }

                current = issuer;
            }

            return false;
        }

        private static bool ValidateHostName(string hostName, BcX509Certificate leaf)
        {
            try
            {
                leaf.CheckValidity(DateTime.Now);
            }
            catch (Exception)
            {
                return false;
            }

            ICollection san = leaf.GetSubjectAlternativeNames();
            if (san != null && san.Count > 0)
            {
                foreach (object entryObj in san)
                {
                    var entry = entryObj as IList;
                    if (entry == null || entry.Count < 2)
                    {
                        continue;
                    }

                    // GeneralName.dNSName == 2
                    if (Convert.ToInt32(entry[0]) == GeneralName.DnsName)
                    {
                        string dns = Convert.ToString(entry[1]);
                        if (MatchesPattern(hostName, dns))
                        {
                            return true;
                        }
                    }
                }

                // Havia SANs e nenhum cobriu o host: CN nao deve ser usado como fallback.
                return false;
            }

            return MatchesPattern(hostName, ExtractCommonName(leaf.SubjectDN.ToString()));
        }

        private static string ExtractCommonName(string distinguishedName)
        {
            if (string.IsNullOrEmpty(distinguishedName))
            {
                return null;
            }

            foreach (string part in distinguishedName.Split(','))
            {
                string trimmed = part.Trim();
                if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                {
                    return trimmed.Substring(3).Trim();
                }
            }

            return null;
        }

        internal static bool MatchesPattern(string hostName, string pattern)
        {
            if (string.IsNullOrEmpty(hostName) || string.IsNullOrEmpty(pattern))
            {
                return false;
            }

            if (pattern.StartsWith("*.", StringComparison.Ordinal))
            {
                string suffix = pattern.Substring(1);
                if (!hostName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                // O curinga cobre exatamente um rotulo.
                string prefix = hostName.Substring(0, hostName.Length - suffix.Length);
                return prefix.Length > 0 && prefix.IndexOf('.') < 0;
            }

            return string.Equals(hostName, pattern, StringComparison.OrdinalIgnoreCase);
        }

        private static IEnumerable<X509Certificate2> GetTrustedRoots()
        {
            yield return new X509Certificate2(Convert.FromBase64String(TlsRoots.DigiCertGlobalRootG2));
            yield return new X509Certificate2(Convert.FromBase64String(TlsRoots.MicrosoftTlsRsaRootG2));
        }

        private static X509Certificate2 ToDotNet(BcX509Certificate certificate)
        {
            return new X509Certificate2(certificate.GetEncoded());
        }
    }
}
