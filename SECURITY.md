# Política de Segurança

## Versões suportadas

Apenas a versão mais recente publicada em
[Releases](https://github.com/1xbigbangx1/DriverUpdate/releases) recebe
correções de segurança.

| Versão | Suporte |
|---|---|
| 1.x | ✅ |

## Como reportar uma vulnerabilidade

**Não abra issue pública para problemas de segurança.**

Use uma das opções:

1. **GitHub Security Advisories** (preferido):
   aba *Security* → *Report a vulnerability* neste repositório.
2. **E-mail:** envie para o endereço público do mantenedor no perfil do
   GitHub ([@1xbigbangx1](https://github.com/1xbigbangx1)).

Inclua, se possível:

- versão do app e edição (`modern` / `legacy`);
- versão e arquitetura do Windows;
- passos para reproduzir;
- impacto esperado.

Retorno inicial em até 7 dias. Correções são publicadas em uma nova release
com nota no `CHANGELOG.md`.

## Escopo

Estão no escopo:

- execução de comandos externos (`expand.exe`, `pnputil.exe`) com entrada não
  confiável;
- validação/verificação de pacotes `.cab` baixados;
- falhas de TLS no transporte gerenciado do alvo `net35`;
- escalonamento de privilégio a partir do app (que roda como Administrador).

Fora do escopo:

- falhas do próprio Windows, do `pnputil` ou de drivers de terceiros;
- indisponibilidade ou bloqueio do Microsoft Update Catalog;
- engenharia social contra o usuário.

## Dependências com advisory conhecido

O alvo `net35` embute **BouncyCastle 1.8.9** (MIT) porque não há versão
corrigida compatível com CLR 2.0. Advisories: CVE-2024-29857, CVE-2024-30171,
CVE-2024-30172.

Mitigação: o transporte gerenciado oferta **somente suites ECDHE**, o que
inviabiliza o Marvin Attack (que explora RSA key exchange). O alvo `net48`
não usa essa pilha.

Detalhes em [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Modelo de ameaça resumido

O app roda com privilégios administrativos e instala drivers assinados
obtidos exclusivamente do Microsoft Update Catalog. Ele não aceita URLs
arbitrárias para instalação automática, não executa scripts baixados e não
envia telemetria. A superfície de ataque principal é o parsing do HTML do
Catálogo e a integridade dos pacotes `.cab` (validada pela assinatura do
Windows no momento da instalação).
