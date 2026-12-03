# Changelog

Todas as mudanças relevantes deste projeto são documentadas aqui.

O formato segue [Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/)
e o projeto adere ao [Versionamento Semântico](https://semver.org/lang/pt-BR/).

## [1.0.0] - 2026-12-03

Primeira versão pública.

### Adicionado

- **Build dual-target:** `net48` (modern, `HttpClient` + Schannel) e `net35`
  (legacy, WPF 3.0 + BouncyCastle para TLS 1.2), permitindo executar do
  Windows 7 RTM ao Windows 11, em x86 e x64, sem instalar framework.
- **Launcher único** (`Instalar-e-Executar.bat`) que detecta a versão do
  Windows e abre a edição correta.
- **Enumeração via WMI** (`Win32_PnPSignedDriver`) com deduplicação por
  `DeviceID` e filtro de dispositivos físicos (PCI, USB, HDAUDIO, ACPI, HID,
  DISPLAY, SCSI, BTH).
- **Isenção de Kernel/HAL:** ~74 nós de infraestrutura (núcleos de CPU,
  temporizadores, DMA, PIC, RTC, root hubs, bridges) são marcados como
  `✔ Nativo do Sistema (Kernel)` sem nenhuma requisição de rede.
- **Fila prioritária** de verificação: GPU → Rede → Armazenamento → Áudio →
  Segurança → Chipsets → USB → Periféricos.
- **Proteção anti-throttling do Microsoft Update Catalog:**
  - lotes de 10 dispositivos com pausa de 20s;
  - *circuit breaker* de 70s com contagem regressiva na UI;
  - `Connection: close` em cada requisição (evita sockets zumbis);
  - cache de sessão por Hardware ID;
  - re-tentativa estrita do mesmo dispositivo (nunca pula).
- **Busca com precisão de OEM:** consulta primeiro pelo HWID com `SUBSYS`,
  com fallback para `VEN&DEV` apenas quando não há resultado específico — e
  desativado para dispositivos padrão de `System` que já possuem `SUBSYS`.
- **`VersionComparer`** com prioridade de data sobre versão, regra
  anti-downgrade de SO (`6.x` não substitui `10.0.x`) e filtro anti cross-OEM.
- **Instalação oficial** via download em streaming da CDN da Microsoft,
  `expand.exe` e `pnputil.exe` (`/add-driver ... /install` no Win10/11,
  `-i -a` no Win7).
- **Validação honesta de instalação:** o app re-lê a versão/data real do WMI
  e só marca `✅ Atualizado` quando o dispositivo realmente mudou ou há reboot
  pendente (`3010`). Caso o pacote apenas entre no Driver Store, reporta o
  motivo em vez de exibir falso positivo.
- **Preservação de análise:** após instalar, apenas o item afetado é
  atualizado; os demais mantêm seus status.
- **UI/UX:**
  - agrupamento por categoria com `Expander`;
  - filtro por status (`Todos`, `Com Atualização`, `Atualizados`,
    `Não Encontrados`, `Com Erro / Aviso`, `Não Verificados`);
  - `Ocultar Nativos (Kernel)` ativo por padrão;
  - `Recolher Todas` / `Expandir Todas` e recolhimento automático em tempo
    real de categorias sem atualização;
  - barra de progresso inline na linha do driver (download, extração,
    instalação, validação);
  - menu de contexto com instalar, checar no catálogo, re-escanear via WMI,
    copiar Hardware ID e abrir no DriverPack.
- **Logging** detalhado em `app.log` (URL, bytes, INFs, linha de comando,
  exit code e saída completa do `pnputil`).
- **Testes unitários** (MSTest) cobrindo comparador de versões, resolução de
  URL de download, prioridades e parsing de Hardware ID.
- **CI** de build e testes em push/PR e **release automatizado** em tags `v*`.

### Segurança

- Manifesto com `requireAdministrator` (obrigatório para gravar no Driver
  Store).
- Alvo `net35` restrito a suites ECDHE no fallback TLS gerenciado.
- Nenhuma telemetria: o app só se comunica com `catalog.update.microsoft.com`
  e `*.download.windowsupdate.com`.
