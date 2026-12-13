# XenonLauncher: notas de versão

## v1.0.7
- Modo mouse (Select + R3): com Iniciar, Pesquisa, central de notificações, app Xbox ou Game Bar na frente, o analógico esquerdo, o direcional, A e B ficam com o Windows (que já usa o controle nessas telas), em vez de o launcher também mover o ponteiro, clicar e mandar setas, o que fazia tudo acontecer em dobro. O ponteiro continua seguindo o mouse real, e Y, X, Start e LB/RB seguem funcionando. Volta ao controle total quando a janela do sistema fecha; as trocas são anotadas no xbox-mode.log (ideia do Scarlett 0.2.6).
- Home: em um jogo aberto que ainda não está pausado (ex.: rodando atrás do launcher), Y pausa o jogo no Quick Resume (a dica "Y Pausar" só aparece nesses casos, como "X Fechar jogo"). Em qualquer outro tile o Y continua pesquisando. Como o launcher já pausa o jogo sozinho ao ficar na frente, na maioria dos casos o Y segue sendo Pesquisar.
- Home: o nome do jogo não aparece mais em texto por um instante antes do logo. Se o jogo tem um logo no disco que ainda está sendo lido, o nome espera; ele só aparece se o jogo não tem logo ou se a leitura falhou. Vale para os três visuais (Clássico, Hub e Console).
- SteamGridDB: todas as buscas de capa, wallpaper, logo e ícone excluem arte adulta, de piada e com flashes (epilepsia), e wallpapers desfocados são ignorados (ideia do Scarlett 0.2.6).
- Console: o card do meio agora mostra as conquistas do jogo selecionado (desbloqueadas / total, barra e %), e o card da direita virou **Últimas atualizações**: os últimos posts da Steam sobre o jogo em foco (notas de patch/anúncios, com a data). Jogos de outras lojas são achados na Steam pelo nome. Cache em memória; sem rede ou sem posts mostra um aviso.
- Console: o logotipo do jogo (quando existe) aparece no lugar do nome, embaixo da prateleira.
- Modo Xbox: o launcher só toma a tela de volta ao apertar um botão do controle quando nada está na frente, ou só a área de trabalho, a barra de tarefas ou uma notificação. Qualquer outra janela (apps abertos/visão de tarefas, Explorador de Arquivos, apps abertos de propósito) fica com o controle e o launcher não volta sozinho. O motivo é anotado uma vez no `xbox-mode.log` ("Outra janela na frente (classe / processo)").
- Hub: o card de Conquistas agora segue o jogo selecionado (anel com o %, desbloqueadas / total); o card "Últimos 7 dias" continua só no Hub.
- Hub: o layout agora é fluido. O cartão do jogo e os cards ao lado dividem a altura que sobra (em colunas/linhas proporcionais) e os tiles de Recentes crescem ou encolhem com a altura da tela, então ele fica bom em qualquer escala da interface e resolução (antes as medidas eram fixas para 200%).
- Console: o jogo selecionado na prateleira agora cresce por cima do próprio espaço (zoom), sem empurrar os jogos da direita.
- Tela cheia: nova opção **Visual da tela inicial** em Configurações > Aparência, com três visuais que trocam na hora: **Clássico** (o de sempre), **Hub** e **Console**.
- Hub: trilho vertical de ícones à esquerda no lugar do dock, cartão grande do jogo em foco (arte, logo ou nome, detalhes e "Start para jogar"), card de Conquistas (anel com o % de todos os jogos lidos, total desbloqueado e jogos 100% completos), card dos últimos 7 dias (horas e barras por dia) e a linha de Recentes embaixo. As outras páginas ganham margem para o trilho.
- Console: as páginas viram abas de texto no topo (no lugar do logo), prateleira de jogos quadrados em que o selecionado cresce e empurra os vizinhos, nome e detalhes do jogo embaixo da prateleira e três cards (Jogos abertos, Conquistas e Últimos 7 dias). A arte do jogo fica ao fundo, escurecida.
- Hub e Console mostram os jogos abertos/pausados (Quick Resume) no começo de Recentes; a opção "Onde ficam os jogos abertos" só aparece no Clássico.
- Os cards usam dados locais (conquistas já lidas, histórico de partidas, jogos abertos) e se atualizam sozinhos; nada novo é baixado.
- Implementação: `MainWindow.HomeStyle.cs` (novo), estilos `ShelfTile`, `DockLabelTab` e `DockLabelHidden` no Theme.xaml, nomes novos no MainWindow.xaml (`ClassicShade`, `StyleShade`, `HubHost`, `ConsoleHost`, `RecentStack`...) e `HomeLook` em AppSettings.

## v1.0.6
- Desempenho com jogo aberto (principalmente no Modo Xbox): quando um jogo está na frente e o launcher só espera atrás dele, entra o "segundo plano": prioridade do processo abaixo do normal, controle lido pela metade da frequência (60 ms / 30 ms), relógio parado, busca de jogos abertos a cada 3 s (antes 1,5 s) e a memória que o launcher não usa devolvida ao Windows. Tudo volta ao normal assim que o launcher ativa, o menu abre ou o jogo fecha.
- Menu sobre o jogo e contador de FPS em jogos em tela cheia: os dois voltam ao topo (sem tirar o foco do jogo) logo depois de abrir e, no contador, a cada 2 s, para aparecerem também em jogos que entram em tela cheia depois. Em tela cheia exclusiva de verdade (estado 3 do Windows) nenhuma janela de outro programa aparece por cima do jogo: nesse caso o menu abre no painel do launcher (que sempre aparece) e o estado fica no `xbox-mode.log`. Antes o menu ficava invisível com o jogo congelado.
- LT/RT na Biblioteca: o temporizador que troca a aba rodava em prioridade baixa e podia não disparar enquanto a tela animava (a aba ficava só destacada). Agora roda em prioridade normal, com 130 ms.
- Modo Xbox: com o atalho de apps abertos (visão de tarefas, Iniciar, app Xbox, Game Bar) na frente, apertar um botão do controle não traz mais o launcher de volta. O launcher só retoma a tela quando o foco foi perdido para algo passageiro (barra de tarefas, aviso). A janela que estava na frente fica no `xbox-mode.log`.
- Trailer (tela cheia): ao fechar com B o seletor volta para a tile do trailer (antes sumia e era preciso apertar B de novo).
- Modo desktop, estilo Steam: o wallpaper do cabeçalho agora segue os cantos arredondados do cartão (antes passava da borda).
- Página de Conquistas (tela cheia): novo resumo no topo com o total de conquistas desbloqueadas, a porcentagem concluída, quantos jogos estão 100% completos e quantos jogos têm conquistas. (A página, com as desbloqueadas recentemente e a lista por jogo, já existia para Steam e Epic.)
- SteamGridDB para jogos adicionados à mão: a busca usava só o nome original do programa ("BFH™"), não o nome que a pessoa deu ("Forza Horizon 6"). Agora procura pelos dois, o nome editado primeiro. Se o SteamGridDB tiver mais de um jogo com esse nome (ex.: "EmulationStation" e "EmulationStation (Program)"), tenta cada um até achar capa, wallpaper ou logo. A busca na Steam (descrição, capturas) também usa o nome editado primeiro.
- Sem capa quadrada estática, usa as animadas e depois qualquer capa; sem wallpaper 3840×1240, usa os outros tamanhos (o mais largo primeiro). As marcas de "não encontrado" antigas são ignoradas para o launcher tentar de novo.
- Trailers corrigidos: a Steam não oferece mais o mp4 (só streams HLS/DASH), por isso nenhum trailer aparecia. O player em tela cheia agora usa o WebView2 do Windows com o hls.js (incluído em Assets, licença Apache-2.0), como o Scarlett. A tile do trailer mostra só o pôster (sem prévia animada). Controles iguais: A pausa, ◀ ▶ ±10 s, B fecha.
- Descrição, capturas de tela e trailer para jogos que não são da Steam: o launcher acha o jogo pelo nome exato na Steam; se não estiver lá (ex.: Forza Horizon, exclusivos da Epic/GOG, jogos adicionados à mão), usa a página da Microsoft Store/Xbox (capturas e trailer) e depois a da GOG (capturas e texto).
- Quick Resume mais robusto: ao acordar o PC, o jogo pausado fica descongelado (mudo) até a rede voltar (até 25 s) mais 6 s, para ver a volta da rede e do controle com o jogo rodando, e só então é congelado de novo. Antes eram só 8 s fixos.
- Quick Resume: ao continuar um jogo, o launcher espera até 10 s (antes 4 s) a janela responder antes de trazê-la à frente (a memória volta do arquivo de paginação).
- Diagnóstico no `xbox-mode.log`: ao pausar, acordar, retomar e quando um jogo fecha, registra processos, threads ainda rodando, CPU usada, tempo desde a retomada/acordada e o código de saída de cada processo. Serve para descobrir por que um jogo fecha sozinho depois do sono.

## v1.0.5
- Modo desktop, estilo Steam: a capa e o nome do jogo ficam por cima do wallpaper, como na Vitrine (com sombra para leitura).
- Desempenho (desktop): a checagem de jogos abertos usa uma única leitura da lista de processos e roda a cada 3 s.
- README atualizado com as novidades da v1.0.5.
- Modo desktop, Vitrine e estilo Steam: o wallpaper do jogo mantém a proporção da arte (o painel cresce em altura junto com a largura ao maximizar), mostrando a arte inteira em vez de esticar/cortar.
- Modo desktop, Clássico: volta a mostrar só a capa do jogo (sem o wallpaper), como era antes.
- Conquistas do jogo agora aparecem nos três estilos do desktop e na página do jogo do tela cheia: "12 de 50 (24%)", ou "N/D" quando o jogo não tem conquistas (ou a loja não tem lista, como GOG e jogos adicionados à mão). Lido na hora ao escolher o jogo.
- Tela cheia, página do jogo: trailer da loja da Steam na galeria, antes do primeiro print. Com o foco ele toca uma prévia sem som; A abre em tela cheia com som (A pausa, ◀ ▶ avançam 10 s, B fecha).
- Conquista desbloqueada agora toca um som de console (um arpejo de sino de 1,5 s, criado para o Xenon). Toca mesmo com os "Sons de navegação" desligados.
- O xbox-mode.log agora anota quando o PC acorda e quando um jogo fecha (estava pausado? há quantos minutos o PC acordou?), para investigar jogo que fecha sozinho depois do sono.
- LT/RT nas abas da Biblioteca: a aba marcada muda na hora e a página só é refeita quando você para de apertar (antes cada aperto refazia a página inteira e apertar rápido travava).
- Desempenho no tela cheia com jogos pausados/abertos: a verificação dos jogos abertos (a cada 1,5 s) listava todos os processos uma vez por jogo e gerava muito lixo de memória; agora lista uma vez só, guarda o caminho de cada processo e, com todos os jogos pausados e o launcher na frente, olha só a cada 5 s.
- Sons de navegação sem picotar: os cliques agora tocam por um dispositivo de áudio mantido aberto (um atrás do outro, sem cortar o anterior nem reabrir a placa de som a cada clique) e os sons são carregados fora da thread da interface.
- SteamGridDB: a busca do jogo pelo nome ficou mais esperta (jogos adicionados à mão, como "Forza Horizon 6"): tenta várias grafias (palavras coladas, sem ™/parênteses, sem "Deluxe/Edition", sem subtítulo), só aceita o resultado cujo título é o mesmo jogo (mesmas palavras e mesmos números) e os "não encontrado" antigos são esquecidos para buscar de novo.
- Modo mouse (Select + R3): o ponteiro começa no meio da tela e é desenhado pelo próprio launcher por cima de tudo (aparece mesmo onde o Windows esconde o cursor); o controle passa a ser lido em segundo plano o tempo todo, então liga e funciona em qualquer aplicativo e também dentro do launcher.
- Removida a opção "Travar o mouse". Agora, ao apertar algo no controle o cursor some e o launcher ignora o mouse; ao mexer o mouse de verdade ele volta.
- Dormir o PC (menu do jogo, menu de energia e sono por inatividade): o menu sobre o jogo agora fecha antes de dormir, o jogo é pausado e o launcher fica na Home. Antes o menu ficava aberto e o botão que acordava o PC apertava "Dormir" de novo. Ao acordar o launcher sempre volta para a Home, com os jogos pausados em "Jogos abertos".
- Estatísticas mais simples e com visual novo (desktop e tela cheia): destaque da semana com variação, 4 números (30 dias, total, média por sessão, sequência), últimos 7 dias, top 5 mais jogados com capa, por semana e horário em que você joga. No tela cheia a página ocupa a tela inteira.
- Estilo Steam (desktop): o botão "Adicionar jogo" agora reserva o lugar (só ícone), então o menu do topo não pisca nem pula ao abrir "Adicionados por mim".
- Estatísticas redesenhadas, iguais no modo desktop e no tela cheia (tela cheia agora ocupa quase toda a tela): destaque da semana com variação, 30 dias, médias, sessões, jogos jogados, sequência atual/melhor, dia mais intenso, últimos 7 dias, por semana, por dia da semana, horário em que você joga, por mês, biblioteca por loja, mais jogados com capa e sessões recentes.
- Estilo Steam: a faixa do topo agora tem só ícones (com dica ao passar o mouse) e sem os botões Steam/Epic/GOG, para não invadir a busca; a loja do jogo já aparece nas informações dele.
- Estilo Vitrine: o wallpaper do painel grande agora respeita os cantos arredondados.
- Modo desktop, estilo Steam: o menu lateral sobe para a barra de cima, na mesma linha do campo de pesquisa (as páginas continuam as mesmas), e a lista de jogos ganha a largura toda.
- Modo desktop, estilo Vitrine: corrigido o espaço vazio acima e abaixo do painel grande (a linha do topo crescia com a altura do menu lateral).
- Configurações > Sistema > Novidades desta versão agora abre uma janela com a lista completa de mudanças (↑ ↓ rola, B fecha) em vez de só mandar para o sino; o aviso no sino só aparece logo após atualizar.
- Removida a opção "Preto puro (OLED)".
- Removida a cor do menu/fundo seguindo a capa do jogo no modo tela cheia. Agora existe Aparência > Cor de destaque (Azul padrão, Verde, Roxo, Rosa, Laranja, Vermelho, Amarelo, Branco), que vale para botões, foco, brilhos e fundo, também no modo desktop.

- Modo desktop, novo visual ("C"): painel de detalhes com o wallpaper do jogo no topo (esmaecendo para o fundo), capa quadrada sobre o canto com o nome ao lado, faixa de atualização pendente e cartões de informação (tempo de jogo, último jogo, desenvolvedora, lançamento, conquistas, gêneros). Menu lateral ganhou "Com atualização" e "Abertos", com contagem. O visual anterior está no zip da v1.0.4.

- Modo desktop: três estilos de biblioteca, escolhidos em Configurações > Aparência > Estilo da biblioteca: Clássico (o visual C: lista + detalhes), Vitrine (painel grande do jogo escolhido, com wallpaper, capa, botões e informações, e a grade de capas embaixo) e Estilo Steam (lista estreita à esquerda e detalhes largos com wallpaper e capa). A troca vale ao fechar as configurações. Nos estilos Vitrine e Steam o cabeçalho de ordenação da lista fica escondido.

## v1.0.4

Novidades

- **Quick Resume:** ao voltar ao launcher, o jogo aberto é pausado (congelado, sem som e com a memória liberada) e fica na faixa **Jogos abertos** da Home, com as etiquetas "Aberto" e "Pausado". Um clique acorda o jogo exatamente onde parou. Jogos com anti-cheat (EasyAntiCheat, BattlEye) só são silenciados. Com pouca memória ao abrir outro jogo, o pausado mais antigo é fechado, usando o mesmo cálculo de memória do Scarlett. Os pausados sobrevivem à troca de modo e ao reinício do launcher.
- **Quick Resume configurável** (Configurações > Jogos): liga/desliga, onde ficam os jogos abertos (faixa própria ou no começo de Recentes), memória reservada (4 a 24 GB) e pausar os jogos antes do PC dormir. Em cada jogo, Opções do jogo > Quick Resume permite nunca pausá-lo.
- **Aplicativos em Jogos abertos:** Steam, navegador, Explorador de Arquivos e outros aplicativos abertos pelo launcher aparecem junto com os jogos e podem ser fechados pelo menu. Eles nunca são congelados.
- **Menu dentro do jogo, com cara de console:** segure Select + Start por 1 segundo para abrir o menu por cima do jogo (também no Modo Xbox, com leitura do controle em segundo plano). A arte do jogo fica escurecida ao fundo; à esquerda ficam o nome, o tempo da sessão, um grande botão Continuar e uma grade com Suspender jogo, Voltar à biblioteca, Fechar, Forçar fechamento, Dormir o PC, Reiniciar e Desligar (direcionais movem pela grade). À direita, tempo jogado, último jogo e as **conquistas**, com as desbloqueadas mais recentes primeiro e depois as próximas a desbloquear (jogos da Steam e da Epic). Também abre sobre aplicativos, sem o painel de conquistas. Os botões **Contador de FPS** (ligar/desligar e formato) e **Energia** (dormir, reiniciar, desligar) abrem submenus, com Voltar (B), para o menu caber na tela; o contador volta quando você continua o jogo.
- **Overlay de desempenho:** FPS, tempo de quadro, CPU, GPU, RAM e bateria por cima do jogo, em quatro layouts (Mínimo, Em linha, Compacto e Completo), com posição e tamanho à escolha. O FPS precisa de uma permissão do Windows dada uma vez (Configurações > Jogos > Contador de FPS). O FPS também funciona com jogos Direct3D 9 e, quando o jogo não emite eventos DXGI (OpenGL, Vulkan, jogos antigos da GOG), usa os eventos do kernel gráfico.
- **Aviso de atualização no card:** jogos com atualização pendente na Steam, Epic ou GOG mostram "Atualização disponível" nos cards. O botão Atualizar de um jogo da Steam abre a Steam já na página dele.
- **Opções de inicialização por jogo** (por exemplo `-windowed`), nos dois modos.
- **Downloads em fila:** um de cada vez, com Subir, Descer e Remover.
- **Resolução da tela** em Configurações > Sistema, com reversão automática em 15 segundos.
- **Escala da interface** (100% a 200%) no lugar do Modo TV. 200% é o tamanho anterior; 100% deixa tudo menor para monitores pequenos.
- **Configurações reorganizadas em 5 abas:** Geral, Aparência, Jogos, Contas e Sistema. Opções que dependem de outra só aparecem quando ela está ligada.

Melhorias

- A atualização do XenonLauncher só é instalada com nenhum jogo aberto.
- Ao entrar no Modo Xbox do Windows, o launcher aberto no modo desktop passa sozinho para tela cheia.

- **Aba Amigos redesenhada para controle:** lista com todos os amigos (online primeiro, depois offline). Cada linha mostra avatar, nome, estado (Online/Ausente/Ocupado ou "Offline · visto há X") e, ao lado, o jogo atual ou o último jogo, com os botões **Abrir chat** (chat da Steam com teclado) e **Ver perfil** (abre o perfil na Steam). A aba abre já no primeiro amigo, no topo. Esquerda/direita alterna entre Chat e Perfil; cima/baixo troca de amigo.

- **Bandeja do sistema (modo desktop):** o menu do ícone tem visual próprio (cores do modo desktop, ícone do jogo + nome) e mostra os últimos jogos jogados (até 8), iniciando o jogo direto dali, como no Playnite. O ícone agora fica na bandeja também com a janela aberta (quando "Continuar na bandeja ao fechar" está ligado).
- **Loja:** os cards agora dividem a largura real da página em colunas iguais e preenchem a tela inteira, em qualquer resolução (acabou o espaço vazio ao lado na primeira abertura).

- **Fechar jogos abertos pela Home:** com o foco num jogo ou aplicativo de "Jogos abertos" (ou nos Recentes), o botão X vira "Fechar jogo" (aperte duas vezes para confirmar). O jogo pausado é acordado e fechado normalmente.
- **Tela "Abrindo o jogo":** a capa agora aparece inteira, sem cortar, em qualquer proporção.

- **Página Conquistas (modo tela cheia):** novo ícone de troféu na barra de baixo. Mostra as últimas conquistas desbloqueadas e os jogos da Steam e da Epic com progresso (barra, "12 de 50 · 24%"), os com desbloqueio mais recente primeiro. A abre as conquistas do jogo (as mais recentes primeiro, depois as bloqueadas); B volta à lista. Os números são lidos em segundo plano e compartilhados com o modo desktop. A antiga opção "Conquistas" dentro das opções do jogo foi removida.
- **Quick Resume, mais seguro:** ao fechar jogos pausados para liberar memória, o jogo é acordado, recebe o pedido normal de fechar e tem até 20 s para salvar; se não fechar, não é morto e volta para Jogos abertos. Se o Windows não deixar fechar um jogo, o launcher avisa e mantém o jogo em Jogos abertos. Se o processo da janela não puder ser congelado, o resto é descongelado (nada fica meio congelado).
- **Atualizações:** ao iniciar, o launcher apaga os instaladores antigos baixados em atualizações anteriores (cerca de 110 MB cada).

- **Pop-ups de conquista por cima do jogo (modo tela cheia):** quando você desbloqueia uma conquista num jogo da Steam ou da Epic, aparece um cartão no visual do launcher com a imagem da conquista, o nome, a descrição, a raridade, o jogo e o progresso (barra, "12 de 50 · 24%"). Vários desbloqueios entram em fila. Em Configurações > Jogos: ligar/desligar, escolher a posição (6 opções) e "Testar o pop-up". Com chave da API da Steam o launcher confere a contagem a cada 30 s (leve); sem chave, e na Epic, lê a lista cerca de 1 vez por minuto.
- **Armazenamento (Configurações > Sistema):** cada disco (interno, cartão microSD, outros) com espaço livre/total, barra de uso e quanto os jogos instalados nele ocupam. Aperte num disco para ver os jogos dele, do maior para o menor (os tamanhos que a loja não informa são medidos em segundo plano).

- **Dormir ao ficar parado (modo tela cheia):** em Configurações > Sistema, dois tempos separados (na bateria e na tomada: Desligado, 5, 10, 15, 20, 30, 45 min, 1 h, 2 h). Sem teclado, mouse nem controle por esse tempo, aparece um aviso no centro da tela (por cima do jogo também) com contagem de 30 s; qualquer botão ou movimento cancela (e o botão do controle não vira clique no launcher). Em 0, o PC dorme, e os jogos abertos são pausados antes pelo "Pausar jogos ao dormir". Um vídeo ou programa que peça para manter a tela ligada segura o sono, exceto com um jogo aberto. Padrão: desligado. Os passos ficam no xbox-mode.log.

- **Som depois de acordar o PC com jogo pausado:** ao acordar, o Windows refaz os dispositivos de som e um jogo congelado não responde, deixando o sistema sem som até fechar o jogo. Agora, ao acordar, cada jogo pausado é descongelado (mudo) por cerca de 8 s para o som se refazer e congelado de novo. Os passos ficam no xbox-mode.log ("O PC acordou: descongelando…").

- Modo desktop: aviso de atualização pendente do jogo (ícone ao lado do nome na lista e faixa "Atualização pendente" nos detalhes, que acompanham a verificação de atualizações).
- Configurações > Jogos: "Atalho do menu" dentro do jogo, com 2 opções: Select + Start (segurar 1 s) ou botão Xbox/Guide (um toque, lido por XInputGetStateEx; só controles Xbox; a Barra de Jogos do Windows pode capturar o botão).
- Correção: conquistas no menu do jogo às vezes não apareciam (a resposta em cache era descartada porque o menu ainda não estava registrado; qualquer erro na leitura deixava "Carregando conquistas…" para sempre).
- Correção: "Dormir o PC" (menu do jogo, menu de energia e atalhos) travava ao voltar: a chamada rodava na thread da interface e o aviso de suspensão (que pausa os jogos) esperava por ela. Agora roda em outra thread e a espera tem limite de 3 s.
- Chat de amigos: o teclado agora garante que o chat da Steam esteja na frente e clica na caixa de texto (logo acima do teclado) antes de digitar, e de novo ao mostrar o teclado ou perder o foco; o texto antes não chegava ao chat porque a caixa não tinha o foco. O passo fica no xbox-mode.log ("Chat: caixa de texto focada").
- Quick Resume: a linha de jogos abertos (e a primeira parte de Recentes) mostra só jogos; aplicativos ficaram de fora por enquanto.
- Menu dentro do jogo: Select + Start abre na hora (antes era preciso segurar 1 s).
- Controle como mouse no Modo Xbox: com a Steam (ou outro programa) na frente o XInput não entrega nada ao launcher, então a leitura em segundo plano (BackgroundPad) agora também traz os analógicos e o R3, e fica ligada o tempo todo no Modo Xbox. Antes o Select + R3 nunca chegava.
- Opções do jogo (engrenagem): "Editar informações" agora reúne o nome, as opções de inicialização e o Quick Resume do jogo numa só tela (os dois últimos saíram da lista do menu). Novo botão de troféu ao lado da engrenagem na página do jogo (Steam e Epic instalados): abre as conquistas daquele jogo na página Conquistas.
- Desempenho no modo tela cheia: a leitura do controle (XInput e winmm, que podem levar alguns milissegundos quando não há controle ligado) agora roda em outra thread, e a interface só pega a última leitura; ajustes de inicialização do .NET (sem PGO, GC concorrente).
- Modo desktop: o visual dos detalhes voltou ao original (só a capa quadrada, sem wallpaper); o aviso de atualização pendente continua.
- Controle como mouse (novo): **Select + R3** liga e desliga em qualquer lugar (também sobre jogos e janelas da Steam). Analógico esquerdo move o cursor (LT deixa lento), analógico direito rola, A clica (segurar arrasta), B clique direito, X teclado na tela, Y Enter, direcional = setas, LB/RB voltar/avançar, Start tecla Windows. Um aviso aparece na parte de baixo da tela. Com o modo ligado a navegação do launcher fica pausada. Não funciona no modo desktop (janela própria, que já usa o mouse).
- Correção do build: faltavam `IdleSleepBattery`, `IdleSleepPlugged` e `IdleSleepChoices` em `AppSettings`.
- Chat de amigos: teclado bem mais baixo (276 DIP, teclas menores) para o chat da Steam ficar visível, com linha de prévia do texto digitado; o controle agora é lido em segundo plano enquanto o chat está aberto (BackgroundPad), então os botões funcionam com a janela da Steam na frente.
- Modo Xbox: o botão "Modo desktop" do menu rápido continua visível, mas apagado e indisponível.

## v1.0.0

Primeira versão pública do XenonLauncher.

- Biblioteca única com Steam, Epic e GOG (e jogos adicionados à mão), com filtros, ordem e pesquisa com teclado na tela.
- Feito para o controle, em tela cheia, com o visual "Xenon Glow": início em vitrine, dock flutuante, abertura animada e tela de carregamento.
- Página do jogo com detalhes, galeria, Jogar / Parar / Forçar fechamento, favoritos, desinstalar e edição de nome, capa, logo e wallpaper.
- Instalação e atualização de jogos da Epic e da GOG pelo launcher, com Downloads (pausar, retomar e cancelar).
- Capas, wallpapers e logos automáticos (SteamGridDB).
- Loja e Amigos da Steam, com chat em tela cheia.
- Estatísticas de tempo de jogo (por dia, por semana e mais jogados).
- Menu rápido (Select ou avatar) com volume, rede, atalhos e energia; notificações em cartões.
- Modo desktop no estilo do Windows 11 (F11 alterna).
- Atualização automática com notas de versão dentro do launcher.
- Português, English e Español.
