<p align="center"><img src="assets/banner.png" alt="XenonLauncher" width="600"></p>

# XenonLauncher

Launcher de jogos para Windows em **tela cheia, feito para o controle**. Reúne **Steam, Epic Games e GOG** numa só biblioteca, com um visual escuro e luminoso ("Xenon Glow"), e também abre em **modo desktop** quando você prefere o mouse.

![Tela inicial do XenonLauncher](docs/inicio.png)

## Principais funções

- **Todas as lojas num lugar só:** Steam, Epic e GOG, além de jogos e programas que você adiciona à mão. Instalados e não instalados, com filtro por loja, ordem (último jogado, nome, tamanho) e **pesquisa** com teclado na tela.
- **Feito para o controle:** navegação completa com direcionais, **A/B/X/Y**, **LB/RB** (páginas da dock) e **LT/RT** (abas dentro da página). Dicas dos botões na tela, sons suaves e animações leves.
- **Início em vitrine:** a arte do último jogo ocupa a tela, com os jogos recentes embaixo e uma dock flutuante (Início, Biblioteca, Pesquisar, Loja e Amigos). Abertura animada e tela de carregamento ao iniciar um jogo.
- **Página do jogo:** descrição, desenvolvedora, gêneros, tempo de jogo, jogadores agora e galeria. **Jogar**, **Parar** e **Forçar fechamento** se o jogo travar ao abrir; favoritar, desinstalar e editar nome, capa, logo e wallpaper.
- **Instalar, atualizar e baixar:** jogos da Epic e da GOG são baixados pelo próprio launcher, em fila (um de cada vez, com Subir, Descer e Remover), com progresso, pausar, retomar e cancelar; aviso de versão nova e botão **Atualizar**. A Steam abre a instalação no cliente dela.
- **Capas, wallpapers e logos automáticos** (com a chave do SteamGridDB), para a biblioteca inteira ficar com a mesma cara.
- **Loja e Amigos da Steam:** ofertas, lançamentos e lista de desejos; quem está jogando agora, amigos online e **chat em tela cheia** com o teclado do launcher.
- **Estatísticas:** tempo jogado por dia e por semana, e os jogos mais jogados, com a quantidade de horas.
- **Menu rápido (Select ou avatar):** perfil, volume, rede (Wi-Fi e cabo), Downloads, Estatísticas, Configurações e energia (suspender, reiniciar, desligar, modo desktop e sair). Áudio com escolha de saída e atalho para fones Bluetooth.
- **Opções de inicialização por jogo** (ex.: `-windowed`) e troca de **resolução da tela** com reversão automática em 15 segundos.
- **Menu dentro do jogo:** segure Select + Start com um jogo aberto para abrir, por cima dele, um menu no estilo de console (inclusive no Modo Xbox): continuar, suspender, voltar à biblioteca, fechar, dormir, reiniciar ou desligar, com o tempo da sessão e as conquistas mais recentes do jogo ao lado.
- **Quick Resume:** ao voltar ao launcher, o jogo aberto é pausado (congelado, sem som) e fica na faixa **Jogos abertos** da Home, junto com os aplicativos abertos. Um clique continua de onde parou; os pausados sobrevivem à troca de modo e ao reinício, e o launcher fecha o mais antigo se faltar memória. Configurável por jogo.
- **Overlay de desempenho:** FPS, CPU, GPU, RAM e bateria por cima do jogo, em quatro layouts (Mínimo, Em linha, Compacto e Completo).
- **Notificações:** cartões que deslizam no canto da tela (download pronto, atualização, avisos) e um sino com o histórico.
- **Modo desktop:** janela no estilo do Explorador de Arquivos do Windows 11, com tema claro/escuro, bandeja do sistema e as mesmas funções. **F11** alterna entre os dois modos.
- **Atualização automática e notas de versão** dentro do launcher, com instalador simples.
- **Português, English e Español**, e a interface se ajusta sozinha a qualquer tela, de um notebook a uma TV 4K.
- **Modo Xbox (opcional):** o XenonLauncher pode ser a tela inicial da *Experiência de tela cheia* do Windows 11.

## Novidades da v1.0.9

- **Modo de diagnóstico** (Configurações > Sistema): grava um arquivo `diagnostico.log` com os momentos em que o launcher travou ou ficou lento, para achar a causa de travadinhas.
- **Adicionar um jogo** agora abre um navegador de discos e pastas dentro do launcher, feito para o controle, em vez da janela pequena do Explorador de Arquivos (que continua como primeira opção).
- **Jogos de emulador (primeira parte):** em Configurações > Emuladores, cadastre o RetroArch e escolha a pasta de ROMs de cada plataforma. Os jogos aparecem na aba **Emulados**, com capa do SteamGridDB, e abrem no núcleo certo. Também dá para cadastrar o **ES-DE**: o launcher lê as plataformas, as pastas de ROMs e os emuladores do próprio ES-DE e abre os jogos com os mesmos comandos. Emuladores próprios (Dolphin, PCSX2, Cemu...) chegam na próxima parte.
- O fundo do jogo em foco troca mais rápido num toque e espera você parar ao segurar a direção.

## Novidades da v1.0.8

- **Estante** no lugar do Hub: abas no topo, o jogo em foco (logo ou nome, detalhes e "Start para jogar"), uma ficha com conquistas, tempo de jogo e espaço em disco, e uma prateleira de capas 600x900 em que a do jogo em foco cresce com anel e brilho.

## Novidades da v1.0.7

- **Visual da tela inicial (tela cheia):** em Configurações > Aparência você escolhe entre **Clássico** (título grande sobre a arte do jogo), **Estante** (abas no topo, jogo em foco com uma ficha de dados e prateleira de capas 600x900) e **Console** (abas no topo, prateleira de jogos onde o selecionado cresce, e cards de jogos abertos, conquistas e semana) e **Galeria** (carrossel de capas; o jogo em foco troca a capa pelo wallpaper). A troca é na hora e todas as páginas continuam acessíveis pelo controle (LB/RB).
- Nos visuais Estante, Console e Galeria os jogos abertos (Quick Resume) ficam no começo de Recentes.
- Tudo da v1.0.6 (trailers, Quick Resume mais robusto, SteamGridDB, conquistas) continua valendo.

## Novidades da v1.0.5

- **Cor de destaque** nas Configurações (Azul, Verde, Roxo, Rosa, Laranja, Vermelho, Amarelo e Branco), aplicada a todo o launcher.
- **Notas de versão em janela própria**, abertas pelas Configurações ou ao atualizar.
- **Modo desktop com três estilos de biblioteca:** Clássico (só a capa), **Vitrine** e **Steam** (wallpaper com a capa e o nome por cima, mantendo a proporção da arte mesmo maximizado).
- **Estatísticas redesenhadas**, mais simples e diretas: semana, mais jogados, dias e horários. Ocupam a tela inteira no modo tela cheia.
- **Conquistas** em todos os estilos e na página do jogo ("12 de 50 (24%)" ou "N/D"), e **trailer da Steam** ao lado das capturas de tela, no tela cheia.
- **Modo mouse pelo controle (Select + R3):** ponteiro visível no centro da tela, funciona em qualquer aplicativo e some quando o mouse real volta a ser usado.
- **Dormir o PC** corrigido: ao acordar o launcher volta para a Home e os jogos pausados seguem no Quick Resume.
- **SteamGridDB** com busca de nomes mais tolerante (jogos adicionados à mão, como Forza Horizon 6, agora acham as capas).
- **Som de conquista** como nos consoles, sons de navegação sem picotes e troca de abas (LT/RT) sem travar.
- **Desempenho:** uma única leitura da lista de processos para todos os jogos abertos, checagem mais espaçada com o launcher pausado, menos alocações e menos trabalho em segundo plano nos dois modos.
- O botão OLED foi removido.

## Controles

| Controle | Ação |
| --- | --- |
| Direcionais | Mover |
| **A** | Confirmar / abrir detalhes |
| **B** | Voltar |
| **X** | Favoritar |
| **Y** | Pesquisar (abre o teclado na tela) |
| **LB / RB** | Trocar de página da dock (Início, Biblioteca, Pesquisar, Loja, Amigos) |
| **LT / RT** | Trocar de aba dentro da Biblioteca e da Loja |
| **Start** | Jogar |
| **Select** | Menu rápido |

Teclado: setas, Enter, Esc, F (favoritar), P (jogar), F5 (atualizar), PageUp/PageDown (trocar de aba), F9 (menu rápido), F11 (tela cheia/desktop).

## Instalação

Baixe o instalador `XenonLauncher-Setup-<versão>.exe` na aba **Releases** do GitHub, execute e siga o assistente (não precisa instalar o .NET). Depois, o launcher avisa quando houver versão nova e atualiza por dentro.

Para publicar uma versão: `git tag v1.0.2 && git push origin v1.0.2` (ou Actions > Release > Run workflow para gerar só o instalador). O texto da release vem da seção `## v<versão>` do `NOTAS_PROJETOS.md`.

## Como rodar a partir do código

```
dotnet run --project src/XenonLauncher.App
```

Requer Windows 10/11 e o .NET 8 SDK. Se algo falhar ao abrir, o launcher grava `crash.log` em `%AppData%\XenonLauncher`.

## Código aberto e privacidade

Software livre sob a licença MIT. O XenonLauncher só lê as pastas das lojas neste computador e fala com Steam, Epic, GOG e SteamGridDB para listar jogos e baixar capas. Suas senhas nunca passam pelo launcher (o login abre a página oficial da loja) e as chaves e sessões ficam guardadas só no seu computador.

## Estrutura

- `src/XenonLauncher.Core`: leitura das lojas, contas, downloads, capas e configurações.
- `src/XenonLauncher.App`: o aplicativo WPF (tela cheia em `MainWindow*`, modo desktop em `Desktop*`, tema em `Theme.xaml`).
- `src/XenonLauncher.Fse` e `fse/`: ponte e pacote do Modo Xbox.
- `installer/`: instalador (Inno Setup).
- `assets/`: logotipo, ícone e imagens do instalador.

## Créditos

- Player de trailers: [hls.js](https://github.com/video-dev/hls.js) (Apache-2.0).

Os downloads da Epic usam o [Legendary](https://github.com/legendary-gl/legendary) (GPL-3.0), executado como programa separado. A fonte [Inter](https://github.com/rsms/inter) (SIL Open Font License 1.1) vem junto em `Assets/Fonts`.

## Licença

MIT. Veja `LICENSE`.

- **Quick Resume:** jogos abertos ficam pausados e aparecem na faixa "Jogos abertos" da Home; cards mostram "Atualização disponível" quando há update.
