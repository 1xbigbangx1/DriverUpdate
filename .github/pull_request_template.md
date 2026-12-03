## O que este PR resolve

<!-- Descreva o problema e o comportamento novo. -->

## Como foi validado

<!-- Passos manuais, dispositivos testados, versões do Windows. -->

## Checklist

- [ ] `dotnet test DriverUpdate.slnf -c Release` passa (18/18)
- [ ] Build `Debug` e `Release` sem erros nem avisos novos
- [ ] Nenhum `bin/`, `obj/`, `app.log`, `.exe`, `.dll` ou `.pdb` no diff
- [ ] Não introduzi `ScanDriversAsync()` após instalação
- [ ] Não alterei as pausas anti-throttling sem justificativa
- [ ] Alvo `net35` continua compilável (se toquei em `Core`)
- [ ] Screenshot antes/depois anexado (se mudou UI)

## Issues relacionadas

<!-- Fixes #123 -->
