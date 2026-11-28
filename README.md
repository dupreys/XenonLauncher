<p align="center"><img src="assets/banner.png" alt="XenonLauncher" width="600"></p>

# XenonLauncher

Launcher de jogos para Windows em tela cheia, feito para o controle, com o visual do aplicativo Xbox em tela cheia do Windows: fundo escuro com brilho verde no topo, barra de ícones, cartões arredondados e anel branco no item selecionado. Reúne Steam, Epic Games e GOG numa só biblioteca. Não usa logotipos nem marcas da Xbox.

![Tela inicial do XenonLauncher](docs/inicio.png)

## Recursos

- **Início:** cartão grande "Voltar a jogar" com o último jogo, lista "Jogue a seguir" e a fileira "Recentes".
- **Biblioteca:** abas **Instalado**, **Jogados recentemente** (agrupados por "Última semana" e "Mais antigo"), **Favoritos**, **Steam**, **Epic** e **GOG**. Filtro por loja e ordem (jogado pela última vez, alfabética, tamanho). A grade carrega em blocos, então continua rápida com centenas de jogos.
- **Jogos não instalados:** as abas das lojas mostram também os jogos da sua conta que ainda não estão no computador (esmaecidos). Ao instalar:
  - **Steam:** abre a instalação na Steam, que pede o disco.
  - **GOG:** baixa direto para `Games\GOG\<jogo>` (com instalador offline, GOG Galaxy ou a página da loja como alternativa).
  - **Epic:** abre o Epic Games Launcher e avisa no sino quando terminar.
- **Página do jogo:** **A** abre os detalhes (desenvolvedora, descrição, gêneros, tempo de jogo, jogadores agora, galeria de imagens); **Start** abre o jogo direto, sem passar pela página.
- **Sino de notificações:** jogos novos, capas atualizadas e instalações concluídas.
- **Perfil:** foto e plano de fundo da sua conta Steam, estatísticas, atualizar a biblioteca e Configurações.
- **Menu de energia (Select):** suspender, reiniciar, desligar e sair do launcher.
- **Configurações:** *Sistema* (relógio de 12 horas, pasta de dados, limpar cache, status do Modo Xbox, versão), *Interface* (relógio, dicas dos botões, jogos não instalados, preto puro para OLED, ordem da biblioteca) e *Integrações* (Steam, chave da API da Steam, chave do SteamGridDB, login da Epic e da GOG).
- **Dicas dos botões do Xbox** no canto da tela, que mudam conforme a tela.
- **Modo Xbox:** o XenonLauncher aparece em *Configurações > Jogos > Experiência de tela cheia* do Windows 11 e pode ser a tela inicial do console.
- **Controle:** direcionais movem, **A** confirma, **B** volta, **Y** favorita, **X** atualiza, **LB/RB** trocam de aba, **Start** joga, **Select** abre o menu de energia. Teclado: setas, Enter, Esc, F (favoritar), P (jogar), F5, PageUp/PageDown, F9.

## Código aberto e privacidade

O XenonLauncher é software livre sob a licença MIT (arquivo `LICENSE`): qualquer pessoa pode ler, auditar, copiar e modificar o código. Ele só lê as pastas das lojas neste computador e fala com Steam, Epic, GOG e SteamGridDB para listar jogos e baixar capas. Suas senhas nunca passam pelo launcher (o login abre a página oficial da loja numa janela do Edge WebView2) e as chaves e sessões ficam criptografadas com o Windows (DPAPI) em `%AppData%\XenonLauncher`.

## Instalação

Cada versão publicada no GitHub (aba **Releases**) traz o instalador `XenonLauncher-Setup-<versão>.exe`: baixe, execute e siga o assistente (não precisa do .NET). O instalador cria os atalhos e, se você deixar marcada a opção **Modo Xbox**, instala uma pequena "ponte" que faz o XenonLauncher aparecer em **Configurações > Jogos > Experiência de tela cheia** do Windows 11. Escolha **XenonLauncher (Modo Xbox)** nessa lista para usá-lo como tela inicial do console. Para isso o Windows pede permissão de administrador na instalação. Dentro do Modo Xbox, o launcher grava `%AppData%\XenonLauncher\xbox-mode.log` para ajudar a achar problemas de foco.

Vinha do ArenaLauncher (nome antigo)? Desinstale-o antes; seus dados são movidos para a pasta nova na primeira abertura.

Para publicar uma versão: `git tag v1.0.0 && git push origin v1.0.0` (ou Actions > Release > Run workflow para gerar só o instalador). O texto da release vem da seção `## v<versão>` do `NOTAS_PROJETOS.md`.

## Como rodar a partir do código

```
dotnet run --project src/XenonLauncher.App
```

Requer Windows 10/11 e o .NET 8 SDK.

## Estrutura

- `src/XenonLauncher.Core`: leitura das lojas (Steam, Epic, GOG, manual), contas, downloads da GOG, capas e configurações.
- `src/XenonLauncher.App`: o aplicativo WPF (tema em `Theme.xaml`, tela em `MainWindow.xaml`).
- `src/XenonLauncher.Fse` e `fse/`: ponte e pacote MSIX do Modo Xbox.
- `installer/`: instalador (Inno Setup) e scripts do Modo Xbox.
- `assets/`: logotipo e ícone.

## Licença

MIT. Veja `LICENSE`.
