# Como contribuir

Obrigado pelo interesse! Este documento cobre o essencial para enviar uma
contribuição que possa ser revisada e mesclada sem idas e voltas.

## Antes de abrir uma issue

- Verifique se já existe uma issue semelhante.
- Para **falhas de segurança**, siga [SECURITY.md](SECURITY.md) — não abra
  issue pública.

## Ambiente

| Requisito | Versão |
|---|---|
| Windows | 10 ou 11 (para desenvolver) |
| .NET SDK | 8.0+ |
| Visual Studio | 2022+ com *.NET desktop development* e **WPF 3.0/.NET 3.5 targeting pack** (necessário só para o app `legacy`) |

## Compilando e testando

O guia completo está no [README](README.md#-como-compilar). O mínimo:

```powershell
dotnet restore DriverUpdate.slnf
dotnet test DriverUpdate.slnf -c Release
dotnet build src\DriverUpdate.App\DriverUpdate.App.csproj -c Release
```

O app `legacy` (`net35` + WPF 3.0) **não** compila com `dotnet build` — use o
`MSBuild.exe` do Visual Studio, conforme o README.

## Regras do projeto que não devem ser quebradas

Estas decisões vieram de bugs reais em produção. Mudanças que as contrariem
precisam de justificativa forte e evidência.

1. **Nunca chamar `ScanDriversAsync()` depois de instalar um driver.**
   Isso limpa a coleção e destrói toda a análise já feita. Use
   `DriverEnumerator.RefreshInstalledDriverInfoAsync(driver)` para atualizar
   apenas o dispositivo afetado.
2. **Não remover as pausas anti-throttling** (lotes de 10 + 20s, pacing de
   1200ms, circuit breaker de 70s). O WAF do Microsoft Update Catalog
   responde `HTTP 200` com HTML vazio; sem essas pausas a verificação quebra.
3. **Não confiar no exit code do `pnputil`.** Ele retorna `0` mesmo quando
   apenas copia o `.inf` para o Driver Store. A confirmação real vem do WMI
   (versão/data) ou de `3010` (reboot pendente).
4. **Manter `requireAdministrator` no manifesto.** Sem ele, `pnputil` falha
   com *Acesso negado*.
5. **Manter o alvo `net35` compilável.** Ele é o que permite rodar no
   Windows 7 RTM sem nenhuma atualização. Evite APIs indisponíveis no CLR 2.0
   fora da pasta `Compat/`.

## Padrão de commits

Mensagens curtas, no imperativo, em português ou inglês (seja consistente
dentro do PR). Exemplos:

```
Corrige fallback de SUBSYS em dispositivos de sistema
Adiciona filtro por status na grade
```

Evite commits que misturem refatoração ampla com correção funcional.

## Pull requests

- Um PR por assunto.
- Descreva **o problema** e **como validou**.
- Garanta `dotnet test` verde e build `Debug` + `Release` sem avisos novos.
- **Não inclua** `bin/`, `obj/`, `app.log`, `.exe`, `.dll` ou `.pdb` no diff.
- Se alterar a UI, anexe um screenshot antes/depois.

Use o template de PR — ele traz o checklist.
