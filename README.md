<p align="center"><img src="docs/icon.png" width="128" alt="LimpaApp"></p>

<h1 align="center">LimpaApp</h1>

<p align="center"><b>Desinstalação profunda, limpeza de temporários e drivers do PC — tudo num só programa.</b><br>
Remove programas por completo (com quarentena restaurável e revisão de sobras), limpa temporários e Lixeira e cuida dos drivers usando biblioteca offline ou Windows Update.<br>
Grátis, em <b>português, inglês e espanhol</b> (detecta o idioma do Windows), para Windows 10 e 11 (64 bits).</p>

<p align="center">
<a href="../../releases/latest/download/LimpaApp-Setup.exe"><b>⬇ Baixar o instalador pequeno</b></a> ·
<a href="../../releases/latest">Todas as versões</a>
</p>

![Tela de programas do LimpaApp](docs/tela-programas.png)

---

> [!WARNING]
> **Use por sua conta e risco.** O LimpaApp precisa de administrador (UAC) porque mexe no sistema: encerra processos, executa o desinstalador do próprio programa, remove sobras de pastas, registro, serviços, tarefas agendadas e temporários, e instala/remove drivers. O "Desinstalar e limpar tudo" cria um ponto de restauração antes e manda o que remove para uma quarentena restaurável, mas **nada é apagado sem a sua confirmação** na tela "Revisar sobras". Revise com atenção e faça backup dos seus arquivos.

## O que é

O LimpaApp é um utilitário para Windows que reúne, em duas abas, o que normalmente exige vários programas e idas ao Painel de Controle:

- **Programas** — lista todos os programas instalados, com busca, ordenação (Nome, Tamanho, Data de instalação), detalhes de cada um e duas formas de remoção: a normal (desinstalador oficial) e a **completa**, que ainda caça e remove as sobras.
- **Drivers** — verifica e instala drivers deste PC a partir de uma **biblioteca offline** (Snappy Driver Installer / SDI), do **Windows Update**, de uma pasta de INF ou faz backup dos drivers atuais.

Nada é enviado para a internet, exceto nos recursos de download: **"Baixar da internet"**, **"Baixar biblioteca completa…"**, o download do próprio SDI quando necessário e a verificação de atualização ao abrir.

## Novidades da 1.2.2

- **Dados do programa encontrados de verdade** — a desinstalação profunda agora encontra os dados em `LocalAppData`, `Roaming`, `LocalLow` e `ProgramData` mesmo quando o fabricante tem o mesmo nome do programa (ex.: `VelozBrowser`), para sessão e abas não voltarem ao reinstalar. Dentro da pasta de um fabricante, só entra a subpasta do programa desinstalado (ex.: `Google\Chrome`), e Downloads, Documentos e a quarentena do LimpaApp nunca são apagados.

## Novidades da 1.1.8

- **Nunca apaga pasta de outro programa** — a limpeza só remove arquivos e pastas cujo nome casa com o nome do programa. Pastas que casariam apenas com o fabricante (ex.: `.anaconda`, do Anaconda, ao desinstalar o Kilo, também da "Anaconda, Inc.") pertencem a outro programa e nunca entram na lista de remoção. A mesma proteção vale para chaves de registro, serviços, tarefas agendadas e atalhos.

## Novidades da 1.1.7

- **Atalhos do programa removidos** — a varredura de sobras cobre o Menu Iniciar do usuário e de todos os usuários, a Área de Trabalho e a Barra de Tarefas, removendo os atalhos do programa desinstalado após a sua confirmação na tela de revisão.

## Novidades da 1.1.6

- **Botão Cancelar visível** — na janela "Revisar sobras", o texto do rodapé não fica mais por cima do botão Cancelar.
- **Limpeza completa, sem deixar lixo** — a varredura acha pastas ocultas com ponto + nome na pasta do usuário (ex.: `.qoder`), arquivos soltos na pasta do usuário, `C:\Users\Public` e atalhos da Área de Trabalho e do Menu Iniciar; o registro inclui chaves aninhadas `SOFTWARE\Fabricante\Programa` e `App Paths`, com exportação `.reg` antes de apagar.
- **Para o processo antes de remover** — encerra o aplicativo instalado (incluindo o updater), tenta de novo se um arquivo estiver em uso e, se sobrar algum item, mostra o que sobrou em vez de dizer que limpou tudo.

## Novidades da 1.1.5

- **Tempo estimado de término (ETA)** — durante o download, o status mostra o progresso em relação ao tamanho total (~50 GB) e o tempo estimado restante, ex.: `Baixando pacotes de drivers… 190 MB de ~50,0 GB · 1,92 MB/s · faltam ~7 h 22 min`. A estimativa usa a velocidade média recente; como o SDI baixa por torrent, a velocidade varia conforme os pares disponíveis.

## Novidades da 1.1.4

- **Créditos no rodapé** — o LimpaApp exibe no rodapé "Desenvolvido por Diego Vansavis com Inteligência Artificial" e o crédito ao Snappy Driver Installer (SDI), com detalhes no tooltip.
- **Download da biblioteca de drivers melhorado (1.1.1 a 1.1.3)** — mostra a velocidade (ex.: `76,8 MB baixados · 2,69 MB/s`), retoma de onde parou ao escolher a mesma pasta (os pacotes parciais são mantidos), indica quando está conectando ao torrent do SDI, pode ser minimizado para a bandeja do sistema (o download continua em segundo plano e a janela volta sozinha ao terminar) e, ao cancelar, pergunta se a pasta criada deve ser excluída ou mantida. O botão **Minimizar para a bandeja** fica no próprio cartão de download.

## Novidades da 1.1.0

- **Atualização automática** — ao abrir, já aberto, ao voltar para a janela, ao sair da bandeja e ao reconectar, o LimpaApp reconhece sozinho a versão mais nova pelo manifesto direto da release (sem a API do GitHub), mostra as notas numeradas e, ao clicar em **Atualizar agora** (sem botão Depois; na bandeja, o aviso é pela bandeja), baixa só os arquivos novos ou alterados, confere tamanho e SHA-256, instala e reabre sozinho já atualizado (precisa de internet).
- **Três idiomas automáticos** — o programa e o instalador reconhecem o idioma do Windows: português (Brasil), inglês ou espanhol; outros idiomas usam o inglês. Guias rápidos traduzidos no instalador e no Menu Iniciar.

## Recursos da 1.0.0

- **Desinstalação completa em um clique** — ponto de restauração, encerramento de processos do programa, desinstalador oficial em modo silencioso e varredura de sobras (pastas, registro, serviços, tarefas agendadas, inicialização e temporários).
- **Revisar sobras** — antes de apagar qualquer coisa, uma tela lista tudo o que foi encontrado; você marca o que quer remover. Nada é apagado sem a sua confirmação.
- **Quarentena restaurável** — arquivos e pastas removidos vão para `C:\ProgramData\LimpaApp\Quarantine`; chaves de registro, serviços e tarefas são exportados antes de serem excluídos. Dá para abrir a quarentena direto pelo programa.
- **Limpeza de temporários e Lixeira** — mostra quanto espaço será liberado antes de remover, com opção de esvaziar (ou não) a Lixeira.
- **Aba Drivers offline-first** — escaneia o PC com a biblioteca SDI (~2 s) sem baixar nada e instala só o que você marcar, extraindo o INF do pacote `.7z` e aplicando com o `pnputil`.
- **Biblioteca completa para levar a qualquer PC** — "Baixar biblioteca completa…" baixa todos os pacotes do SDI pelo torrent oficial (~50 GB, pode levar horas, dá para cancelar) para uma pasta sua, útil para instalar drivers offline em outros PCs ou depois de formatar.
- **Windows Update** — "Baixar da internet" consulta o Windows Update Agent e instala apenas os drivers que faltam, apagando o cache de download depois.
- **Ferramentas de técnico** — instalar todas as INF de uma pasta (apaga a pasta ao concluir com êxito) e exportar os drivers deste PC com o `pnputil`.
- **Instalador com tutorial** — o instalador mostra o guia rápido como primeira página, instala o tutorial no Menu Iniciar e cria atalhos para abrir, ler o tutorial e desinstalar.

## Como usar

1. Baixe e execute o **instalador pequeno** (`LimpaApp-Setup.exe`, que baixa a versão mais nova do GitHub conferindo tamanho e SHA-256). Ele pede permissão de administrador para instalar em `C:\Program Files\LimpaApp`.
2. No instalador, leia a página de **Informação** (o guia rápido) e siga em frente. Ao final, marque **"Abrir o LimpaApp agora"** se quiser abri-lo na hora.
3. O LimpaApp abre pedindo administrador (UAC) — clique em **Sim**. Os atalhos do Menu Iniciar e da Área de Trabalho já fazem isso automaticamente.
4. Use as abas **Programas** e **Drivers** no topo da janela.
5. **Atualização automática**: o LimpaApp reconhece sozinho a versão mais nova ao abrir e já aberto, mostra as notas numeradas e, ao clicar em **Atualizar agora**, baixa só o que mudou, instala e reabre sozinho já atualizado — não precisa reinstalar manualmente.

O guia rápido também fica instalado em `C:\Program Files\LimpaApp\doc\TUTORIAL.txt` e no Menu Iniciar em **LimpaApp › Tutorial do LimpaApp**.

## Aba Programas

Lista todos os programas instalados com nome, fabricante, versão, tamanho e data de instalação.

| Recurso | O que faz |
|---|---|
| **Busca** | Filtra por nome ou fabricante enquanto você digita. |
| **Ordenar por** | Nome, Tamanho ou Data de instalação. |
| **Detalhes** | Ao clicar num programa: fabricante, versão, tamanho, data, local de instalação, chave de registro e o botão **Abrir pasta de instalação**. |
| **Desinstalar normalmente** | Abre o desinstalador do próprio programa, como no Painel de Controle. Indicado para uma remoção comum. |
| **Desinstalar e limpar tudo** | Remove o programa por completo: ponto de restauração, encerra processos, desinstalador silencioso, procura sobras e abre a tela **Revisar sobras** para você escolher o que remover. |
| **Abrir quarentena** | Abre a pasta `C:\ProgramData\LimpaApp\Quarantine` no Explorer, onde ficam os arquivos removidos. |
| **Limpar temporários e Lixeira** | Mostra quanto espaço será liberado antes de remover, a partir de `%TEMP%` e `C:\Windows\Temp`. A Lixeira só é esvaziada se você marcar a caixa. Arquivos em uso são ignorados; arquivos pessoais não são tocados. |

### O que o "Desinstalar e limpar tudo" faz

1. Cria um **ponto de restauração** do Windows (pode demorar um pouco).
2. Encerra os **processos** relacionados ao programa.
3. Executa o **desinstalador oficial** em modo silencioso.
4. Procura **sobras**: pastas de instalação e de dados (`LocalAppData`, `Roaming`, `LocalLow`, `ProgramData`), chaves de registro, serviços, tarefas agendadas, entradas de inicialização, atalhos e arquivos temporários.
5. Abre a tela **Revisar sobras**: você marca o que remover. Nada é apagado sem a sua confirmação; há atalhos "Selecionar tudo" e "Limpar seleção".
6. Os arquivos e pastas selecionados vão para a **quarentena** e as chaves de registro, serviços e tarefas são **exportados antes de serem excluídos**.

No final, a tela de resultado mostra quantos itens foram removidos, quanto espaço foi liberado e o que não pôde ser removido, com botão para abrir a quarentena.

## Aba Drivers

![Aba Drivers do LimpaApp](docs/tela-drivers.png)

Funciona **offline por padrão**: a biblioteca é uma pasta com o SDI (ex.: `E:\DRIVERS OFFLINE`), contendo os executáveis do SDI, a pasta `drivers` com os pacotes `.7z` e a pasta `indexes`. O LimpaApp encontra a biblioteca sozinho (e guarda o caminho escolhido em `C:\ProgramData\LimpaApp\drivers-library.txt`).

| Recurso | O que faz |
|---|---|
| **Verificar drivers** | Compara os dispositivos deste PC com a biblioteca offline e lista os drivers que podem ser atualizados ou que estão ausentes. Nada é baixado da internet. |
| **Instalar selecionados** | Instala os drivers marcados usando os pacotes da biblioteca, sem internet (extrai o INF do `.7z` e aplica com o `pnputil`). |
| **Baixar da internet** | Procura e instala os drivers que faltam pelo Windows Update. Precisa de internet; o cache de download é apagado ao final. |
| **Biblioteca offline** | Mostra a pasta em uso, quantidade de pacotes, tamanho e categorias (chipset, áudio, vídeo, rede, etc.). **Alterar pasta…** troca a biblioteca; **Abrir pasta** abre a pasta no Explorer. |
| **Baixar biblioteca completa…** | Baixa todos os pacotes de drivers do SDI pelo torrent oficial (cerca de 50 GB; pode levar horas) para uma pasta que você escolher. Mostra a velocidade, pode ser minimizado para a bandeja (continua em segundo plano) e, ao cancelar, pergunta se a pasta criada deve ser excluída ou mantida. Se o download parar, basta escolher a mesma pasta para retomar de onde parou. |
| **Dispositivos deste PC** | Mostra quantos dispositivos o Windows encontrou e lista os que estão com problema. |
| **Instalar drivers de uma pasta…** | Instala todas as INF de uma pasta (útil logo após formatar o PC). Ao terminar com êxito, a pasta usada é apagada. |
| **Exportar drivers deste PC…** | Faz um backup dos drivers instalados no Windows (INF, SYS, CAT e DLL) para uma pasta escolhida, usando o `pnputil`, para reinstalar depois. |

### Pacotes `.7z` após a instalação

- **Biblioteca própria (sua pasta, ex.: `E:\DRIVERS OFFLINE`)**: os pacotes `.7z` usados **são mantidos** na biblioteca para continuar servindo para instalação offline.
- **Biblioteca baixada pelo LimpaApp** (marcada com o arquivo `.limpaapp-baixado`): os pacotes `.7z` usados **são apagados** depois de instalar, liberando espaço; os temporários, índices e registros da instalação também são limpos.

Nada da biblioteca é modificado fora dos casos acima: o LimpaApp não altera o `sdi.cfg`, as ferramentas nem os pacotes não utilizados.

## Segurança: quarentena, backup e restauração

- **Nada é apagado sem confirmação**: a tela "Revisar sobras" é obrigatória no "Desinstalar e limpar tudo".
- **Quarentena**: arquivos e pastas removidos ficam guardados em `C:\ProgramData\LimpaApp\Quarantine` (botão **Abrir quarentena**).
- **Registro, serviços e tarefas**: são exportados para a quarentena/backup antes de serem excluídos, para restauração manual se necessário.
- **Ponto de restauração**: criado no início do "Desinstalar e limpar tudo" — segunda rede de segurança (*Painel de Controle › Recuperação › Abrir Restauração do Sistema*).
- **Logs**: todas as operações ficam registradas em `C:\ProgramData\LimpaApp\logs`.

### Onde ficam os arquivos

| Caminho | O que é |
|---|---|
| `C:\Program Files\LimpaApp\` | Programa instalado (`LimpaApp.exe`), tutorial (`doc\TUTORIAL.txt`) e desinstalador (`unins000.exe`). |
| `C:\ProgramData\LimpaApp\Quarantine\` | Arquivos, pastas e backups de registro/serviços/tarefas removidos. |
| `C:\ProgramData\LimpaApp\logs\` | Registros e logs das operações. |
| `C:\ProgramData\LimpaApp\drivers-library.txt` | Caminho da biblioteca de drivers offline escolhida. |

## Requisitos

- Windows 10 (1809 ou mais recente) ou Windows 11, **64 bits**.
- Conta de administrador (o programa pede elevação/UAC ao abrir).
- Internet só nos recursos de download: "Baixar da internet", "Baixar biblioteca completa…", o download do SDI quando necessário e a verificação de atualização automática.
- Não precisa instalar o .NET: o executável é autocontido (single-file).

### "O Windows protegeu o computador"

O LimpaApp não tem assinatura digital paga, então o SmartScreen pode avisar na primeira execução. Clique em **Mais informações › Executar assim mesmo**. Você também pode conferir a integridade do instalador baixado:

```powershell
Get-FileHash .\LimpaApp-Setup-1.1.8.exe -Algorithm SHA256
```

## Para desenvolvedores

Aplicativo **WPF em C# (.NET 10)**, executável único autocontido (`win-x64`), com instalador feito em **Inno Setup 6** (português do Brasil, inglês e espanhol).

```
LimpaApp/
  App.xaml / App.xaml.cs          recursos visuais (tema escuro) e inicialização
  MainWindow.xaml / .xaml.cs      interface das abas Programas e Drivers e overlays (revisão, quarentena, download)
  Models/                         AppInfo, DriverModels, LeftoverItem
  Services/
    Loc.cs / LocStrings.cs        detecção do idioma do Windows e traduções (PT, EN, ES)
    UpdateService.cs              atualização automática: consulta a Release mais nova no GitHub,
                                  baixa (confere SHA256), instala em silêncio e reabre o programa
    ProgramScanner.cs             lê os programas instalados do registro
    UninstallService.cs           executa o desinstalador oficial (normal ou silencioso)
    LeftoverScanner.cs            procura pastas, registro, serviços, tarefas, inicialização e temporários
    CleanExecutor.cs              move para a quarentena, exporta registro/serviços/tarefas e exclui
    TempCleaner.cs                limpeza de %TEMP%, C:\Windows\Temp e Lixeira
    DriverService.cs              biblioteca SDI, verificação offline, instalação via pnputil, Windows Update,
                                  instalar por pasta, exportar drivers e download da biblioteca (torrent SDI)
    Logger.cs / NativeMethods.cs / ShellUtil.cs / IconLoader.cs / TextUtil.cs
  Assets/app.ico                  ícone do aplicativo
  Installer/
    LimpaApp.iss                  script do instalador (Inno Setup, PT/EN/ES, página de tutorial)
    TUTORIAL.txt                  guia rápido em português (usado no instalador e instalado em doc/)
    TUTORIAL.en.txt               guia rápido em inglês
    TUTORIAL.es.txt               guia rápido em espanhol
    build-installer.ps1           publica o exe single-file e compila o instalador
  docs/                           imagens usadas neste README
```

### Compilar o aplicativo

```powershell
dotnet build LimpaApp/LimpaApp.csproj -c Release
```

Requer o .NET 10 SDK. O resultado fica em `LimpaApp/bin/Release/net10.0-windows/LimpaApp.exe`.

### Gerar o instalador

```powershell
powershell -ExecutionPolicy Bypass -File LimpaApp/Installer/build-installer.ps1
```

O script lê a versão de `<Version>` no `LimpaApp.csproj`, publica o aplicativo como executável único (`dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`), compila `Installer/LimpaApp.iss` com o `ISCC.exe` do Inno Setup 6 (passando a versão) e copia o resultado (`LimpaApp-Setup-x.y.z.exe`) para a raiz do workspace. O Inno Setup pode estar instalado normalmente ou em `_build_tools\innosetup\ISCC.exe`.

### Publicar uma atualização

O aplicativo instalado se atualiza sozinho ao abrir, com base na **Release mais recente** do GitHub (`diegovansavis/LimpaApp`):

1. Aumente a versão um passo só em `LimpaApp.csproj` e escreva as notas numeradas em `Installer/release-notes.md`.
2. Envie para a `main`: o GitHub Actions compila, gera `manifest.json` (versão, notas, tamanho e SHA-256 de cada arquivo), o instalador pequeno e a Release `v<versão>`.

O LimpaApp instalado confere o manifesto pelo link direto `releases/latest/download/manifest.json` (sem a API do GitHub), compara com a própria versão e, havendo uma mais nova, mostra as notas numeradas; ao clicar em **Atualizar agora**, baixa só os arquivos novos ou alterados conferindo tamanho e SHA-256, instala e reabre sozinho.

## Grátis e completo

O LimpaApp é **grátis e completo**, sem versão paga, sem função bloqueada e sem anúncios.

## Licença e créditos

- **Desenvolvimento**: LimpaApp foi desenvolvido por **Diego Vansavis** com o apoio de **Inteligência Artificial**.
- **Drivers — Snappy Driver Installer (SDI)**: a aba Drivers usa o [Snappy Driver Installer / SDI Origin](https://www.snappy-driver-installer.org), projeto de código aberto licenciado sob a **GPLv3**, e seus pacotes de drivers (driverpacks), mantidos pela comunidade do SDI/SamLab. Todo o mérito pela detecção, pelos índices e pelos pacotes de drivers é dos autores do SDI e dos mantenedores dos driverpacks; o LimpaApp apenas orquestra o SDI (escaneamento, instalação via `pnputil` e download dos pacotes pelo torrent oficial).
- **Windows Update e pnputil**: "Baixar da internet" usa o Windows Update Agent e as instalações usam o `pnputil`, ambos recursos do próprio Windows.
- **Ferramentas**: aplicativo em .NET 10 (WPF), executável único autocontido; instalador feito com [Inno Setup](https://jrsoftware.org/isinfo.php).
- **Licença de uso**: gratuito. Sem garantia — use por sua conta e risco.

Feito para técnicos e usuários domésticos que reinstalam, limpam e atualizam muitos PCs.
