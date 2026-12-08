# XenonLauncher: notas de versão

## v1.0.2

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
