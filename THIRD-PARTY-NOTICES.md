# Third-Party Notices

Este projeto usa as bibliotecas abaixo. Cada uma permanece sob sua própria
licença; os textos completos estão nos pacotes NuGet originais.

| Dependência | Versão | Licença | Uso no projeto |
|---|---|---|---|
| [HtmlAgilityPack](https://github.com/zzzprojects/html-agility-pack) | 1.11.72 (`net48`) / 1.4.9.5 (`net35`) | MIT | Parsing do HTML retornado pelo Microsoft Update Catalog |
| [BouncyCastle](https://www.bouncycastle.org/csharp/) | 1.8.9 | MIT | Pilha TLS 1.2 gerenciada usada **apenas** no alvo `net35` |
| [AsyncBridge](https://github.com/tejacques/AsyncBridge) | 0.3.1 | MIT | Shim de `async/await` para CLR 2.0 no alvo `net35` |
| [Microsoft.NETFramework.ReferenceAssemblies](https://github.com/microsoft/dotnet) | 1.0.3 | MIT | Somente build (PrivateAssets=All), não é distribuído |

---

## Nota de segurança: BouncyCastle 1.8.9

O alvo `net35` (Windows 7 RTM, CLR 2.0) embute **BouncyCastle 1.8.9** porque
não existe versão corrigida (>= 2.3.1) compatível com CLR 2.0.

Advisories conhecidos (NU1902):

- CVE-2024-29857
- CVE-2024-30171
- CVE-2024-30172

**Mitigação aplicada:** o transporte gerenciado oferta **somente suites
ECDHE**. O Marvin Attack (CVE-2024-30171) explora RSA key exchange, que não é
negociado. O alvo `net48` não usa essa pilha — usa `HttpClient` + Schannel do
próprio Windows.

Detalhes de implementação: `src/DriverUpdate.Core/Services/Http/`.

---

## Marcas registradas

Microsoft, Windows, Windows Update e Microsoft Update Catalog são marcas do
grupo Microsoft. Este projeto **não é afiliado, patrocinado ou endossado pela
Microsoft Corporation**.
