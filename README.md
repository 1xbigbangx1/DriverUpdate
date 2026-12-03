# Driver Update Tool

[![Release](https://img.shields.io/github/v/release/1xbigbangx1/DriverUpdate?display_name=tag&sort=semver)](https://github.com/1xbigbangx1/DriverUpdate/releases/latest)
[![CI](https://github.com/1xbigbangx1/DriverUpdate/actions/workflows/ci.yml/badge.svg)](https://github.com/1xbigbangx1/DriverUpdate/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Windows](https://img.shields.io/badge/Windows-7%20RTM%20%E2%86%92%2011-0067C0)](#-compatibilidade)

**[⬇ Baixar DriverUpdate.zip](https://github.com/1xbigbangx1/DriverUpdate/releases/latest)** · [Site](https://1xbigbangx1.github.io/DriverUpdate/) · [Arquitetura](ARCHITECTURE.md) · [Changelog](CHANGELOG.md)

Ferramenta nativa em C# / WPF que lista os drivers instalados, encontra as
atualizações oficiais no **Microsoft Update Catalog** pelo Hardware ID e
instala os pacotes `.cab` usando `expand.exe` e `pnputil.exe`.

Roda do **Windows 7 RTM** (sem Service Pack e sem nenhuma atualização) ao
**Windows 11**, em x86 e x64, **sem instalar framework**.

![Driver Update Tool](docs/img/app.png)

---

## ⬇ Download e uso

1. Baixe **[DriverUpdate.zip](https://github.com/1xbigbangx1/DriverUpdate/releases/latest)**
   e **extraia a pasta inteira** (não execute de dentro do ZIP).
2. Clique com o botão direito em `Instalar-e-Executar.bat` e escolha
   **Executar como administrador** (ou duplo clique e aceite o UAC).
3. Aguarde a análise, marque os drivers desejados e clique em
   **Atualizar Selecionados**.

> [!IMPORTANT]
> O app **exige Administrador** — é o que permite ao `pnputil` gravar no
> Driver Store. Sem elevação, a instalação falha com *Acesso negado*.

O launcher detecta a versão do Windows e abre a edição correta. Para forçar:

```bat
Instalar-e-Executar.bat legacy
Instalar-e-Executar.bat modern
```

---

## 💻 Compatibilidade

| Edição | Runtime | Quando é usada |
|---|---|---|
| `modern\x86` / `modern\x64` | .NET Framework 4.8 | Windows com .NET 4.8 (nativo no 10/11) |
| `legacy\x86` / `legacy\x64` | CLR 2.0 + WPF 3.0 (inbox) | Windows 7 RTM+, ou sem .NET 4.8 |

| Sistema | modern | legacy |
|---|---|---|
| Windows 11 / 10 | ✅ | ✅ |
| Windows 8.1 / 8 | ✅ | ✅ |
| Windows 7 SP1 | ✅ | ✅ |
| Windows 7 RTM (sem SP) | ❌ | ✅ |

A edição `legacy` traz uma pilha **TLS 1.2 própria** (BouncyCastle, em código
gerenciado) porque o Windows 7 sem SP1 não consegue negociar TLS 1.2
nativamente — e o Microsoft Update Catalog exige TLS 1.2. Nada precisa ser
instalado para isso funcionar.

---

## 🚀 Principais características

### Detecção de hardware
- Varredura via WMI (`Win32_PnPSignedDriver`) com deduplicação por `DeviceID`.
- Filtra dispositivos físicos reais (PCI, USB, HDAUDIO, ACPI, HID, DISPLAY,
  SCSI, BTH).
- **Isenção de Kernel/HAL:** ~74 nós de infraestrutura (núcleos de CPU,
  temporizadores, DMA, PIC, RTC, root hubs, bridges) são marcados como
  `✔ Nativo do Sistema (Kernel)` com **zero requisições de rede**.
- **Re-escaneamento pontual:** cada dispositivo pode ser re-lido do WMI
  individualmente, sem apagar a análise dos demais.

### Fila prioritária e proteção anti-throttling
- Ordem: **GPU → Rede → Armazenamento → Áudio → Segurança → Chipsets → USB →
  Periféricos**.
- **Lotes de 10 com pausa de 20s** para não acionar o WAF da Microsoft.
- **Circuit breaker de 70s** quando o Catálogo responde com sobrecarga
  (HTTP 200 com HTML sem `updateMatches`), com contagem regressiva na UI.
- **Anti-zumbi TCP:** `Connection: close` em cada requisição.
- **Re-tentativa estrita:** dispositivo que falhou é re-tentado, nunca pulado.
- **Cache de sessão por HWID:** HWIDs repetidos consultam a web uma única vez.

### Busca com precisão de OEM
- Consulta primeiro pelo HWID **com `SUBSYS`**, evitando baixar pacotes de
  outro fabricante (ex.: pacote HP em placa ASUS).
- Fallback para `VEN&DEV` apenas quando não há resultado específico — e
  desativado para dispositivos padrão de `System` que já possuem `SUBSYS`.

### Comparação de versões
- **Data tem prioridade sobre versão** (trata a data sintética de 21/06/2006
  dos drivers inbox).
- **Anti-downgrade de SO:** pacotes `6.x` (Win 7/8.1) nunca substituem drivers
  nativos `10.0.x` do Windows 10/11.
- **Anti cross-OEM:** portas seriais genéricas rejeitam drivers de celulares.

### Instalação com validação honesta
- Download em streaming da CDN oficial, extração via `expand.exe` e
  instalação via `pnputil.exe` (`/add-driver ... /install` no Win 10/11,
  `-i -a` no Win 7).
- **Sem falsos positivos:** o `pnputil` retorna `0` mesmo quando apenas copia
  o `.inf` para o Driver Store. O app re-lê a versão/data **real** do WMI e só
  marca `✅ Atualizado` se o dispositivo realmente mudou (ou há reboot
  pendente `3010`). Caso contrário, informa:
  *"Pacote adicionado ao repositório, mas o Windows não aplicou ao
  dispositivo"*.
- **Preservação de análise:** só o item afetado é atualizado.
- Log detalhado em `app.log` (URL, bytes, INFs, linha de comando, exit code e
  saída completa).

### Interface
- Grade agrupada por categoria, no estilo Gerenciador de Dispositivos.
- **Filtro por status:** `Todos`, `Com Atualização`, `Atualizados`,
  `Não Encontrados`, `Com Erro / Aviso`, `Não Verificados`.
- **Ocultar Nativos (Kernel)** ativo por padrão.
- **Recolher/Expandir Todas** e **recolhimento automático em tempo real** de
  categorias sem atualização.
- **Progresso inline na linha do driver** (`Baixando 45%`, `Extraindo...`,
  `Instalando...`, `Validando...`).
- **Menu de contexto (botão direito):** Instalar Esta Atualização, Checar no
  Catálogo, Re-escanear Driver no Windows (WMI), Copiar Hardware ID e Abrir no
  DriverPack.
- Busca textual por nome, fabricante, categoria ou Hardware ID.

---

## 🔐 Segurança do fallback TLS (edição legacy)

O alvo `net35` embute **BouncyCastle 1.8.9** porque não existe versão corrigida
compatível com CLR 2.0. Advisories aplicáveis: CVE-2024-29857,
CVE-2024-30171, CVE-2024-30172.

**Mitigação:** o transporte gerenciado oferta **somente suites ECDHE**, o que
inviabiliza o Marvin Attack (que explora RSA key exchange). A edição `modern`
não usa essa pilha — usa `HttpClient` + Schannel do Windows.

Detalhes em [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) e
[SECURITY.md](SECURITY.md).

## 🕵️ Privacidade

Sem telemetria, sem analytics, sem servidor próprio. O app se comunica
exclusivamente com `catalog.update.microsoft.com` e
`*.download.windowsupdate.com`. Nada é enviado para fora do seu computador
além dessas consultas.

---

## 📁 Estrutura da solução

```text
DriverUpdate/
├── DriverUpdate.sln
├── DriverUpdate.slnf                  <- filtro de solução para build/testes via dotnet
├── README.md · ARCHITECTURE.md · CHANGELOG.md
├── CONTRIBUTING.md · SECURITY.md · THIRD-PARTY-NOTICES.md · LICENSE
├── .github/
│   ├── workflows/ci.yml               <- build + testes em push/PR
│   ├── workflows/release.yml          <- 4 binários + ZIP universal em tags v*
│   ├── ISSUE_TEMPLATE/                <- formulário de bug
│   └── pull_request_template.md
├── docs/                              <- GitHub Pages (landing page)
├── dist/                              <- launcher e LEIA-ME incluídos no ZIP
├── src/
│   ├── DriverUpdate.Core/             <- lógica de negócio (multi-target net48 + net35)
│   │   ├── Models/ · Services/ · Services/Http/ · Compat/ · Helpers/
│   ├── DriverUpdate.App/              <- app moderno (WPF, net48)
│   └── DriverUpdate.App.Net35/        <- app legacy (WPF 3.0, net35)
└── tests/
    └── DriverUpdate.Core.Tests/       <- MSTest (18 testes)
```

---

## 🛠️ Como compilar

O app moderno (`net48`) compila com `dotnet`; a edição `legacy` (`net35` +
WPF 3.0) exige o `MSBuild.exe` do Visual Studio, porque o SDK não traz os
*targets* nem os *reference assemblies* do WPF 3.x.

### Testes e edição moderna (`net48`)

```powershell
dotnet restore DriverUpdate.slnf
dotnet test tests\DriverUpdate.Core.Tests\DriverUpdate.Core.Tests.csproj -c Release

# a arquitetura vem de /p:PlatformTarget (nunca de /p:Platform)
& $msb src\DriverUpdate.App\DriverUpdate.App.csproj /restore /t:Rebuild /v:q /nologo `
    /p:Configuration=Release /p:PlatformTarget=x64 /p:OutputPath="...\out\modern\x64\"
```

### Edição legacy (`net35` + WPF 3.0)

```powershell
# 1) Core em net35 (popula o HintPath usado pelo App.Net35)
dotnet build src\DriverUpdate.Core\DriverUpdate.Core.csproj -c Release -f net35

# 2) App legacy — /p:Platform é obrigatório e a saída precisa ser isolada
& $msb src\DriverUpdate.App.Net35\DriverUpdate.App.Net35.csproj /t:Rebuild /v:q /nologo `
    /p:Configuration=Release "/p:Platform=x64" /p:OutputPath="...\out\legacy\x64\"
```

> `$msb` = `C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe`

### Armadilhas conhecidas

| Sintoma | Causa | Solução |
|---|---|---|
| `NETSDK1047` | usou `/p:Platform=x86` no projeto `net48` (SDK-style) | use `/p:PlatformTarget=` |
| `MSB3644` | `dotnet build` no App `net35` | use o MSBuild do Visual Studio |
| `MC1000: ISealable` | pacote NuGet de *reference assemblies* `net35` no WPF | use os refs v3.0 do VS |
| `CS1660` | `LangVersion` < 10.0 | eleve para `10.0` no projeto `net35` |
| `CS8012` | refs v3.0 são todas `I386` | `<NoWarn>$(NoWarn);8012</NoWarn>` |
| `MSB3027` / `MSB3021` | `DriverUpdate.exe` aberto durante o build | feche o app antes de compilar |

### Layout publicado

O release publica **um único** `DriverUpdate.zip` com:

```
DriverUpdate\
  Instalar-e-Executar.bat   <- detecta o SO e abre a build certa
  LEIA-ME.txt
  legacy\x86\   legacy\x64\   -> Windows 7 RTM+ / 8 (CLR 2.0 + TLS via BouncyCastle)
  modern\x86\   modern\x64\   -> .NET 4.8 presente (HttpClient + Schannel)
```

---

## ⚠️ Aviso legal

Este projeto **não é afiliado, patrocinado ou endossado pela Microsoft
Corporation**. Microsoft, Windows e Microsoft Update Catalog são marcas do
grupo Microsoft. Os drivers são obtidos exclusivamente do catálogo oficial e
instalados com as ferramentas nativas do Windows.

O software é fornecido **"como está"**, sem garantia de qualquer tipo. A
instalação de drivers altera o sistema operacional: use por sua conta e risco
e mantenha um ponto de restauração. Licenciado sob [MIT](LICENSE).

## 🤝 Contribuindo

Leia [CONTRIBUTING.md](CONTRIBUTING.md). Para falhas de segurança, siga
[SECURITY.md](SECURITY.md) — não abra issue pública.
