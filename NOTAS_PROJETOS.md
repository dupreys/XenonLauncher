# XenonLauncher: notas de versão

## v1.0.1

- Opções de inicialização por jogo (por exemplo `-windowed`), na tela de opções do jogo, nos dois modos. Valem para Steam, GOG, jogos adicionados à mão e jogos da Epic instalados pelo Xenon.
- Downloads em fila: um de cada vez, com Subir, Descer e Remover para os que esperam.
- A atualização do XenonLauncher só é instalada com nenhum jogo aberto (ela fica baixada e espera).
- Resolução e taxa de atualização da tela em Configurações > Sistema, com reversão automática em 15 segundos se você não confirmar.
- O Modo TV foi substituído pela **Escala da interface** (100% a 200%, em Configurações > Interface). 200% é o tamanho anterior, bom para TV; 100% deixa tudo menor para monitores pequenos.
- Ao entrar no Modo Xbox do Windows, um launcher já aberto no modo desktop muda sozinho para tela cheia.
- **Menu dentro do jogo:** segure Select (View) + Start (Menu) por 1 segundo com um jogo aberto: o menu abre por cima do jogo, sem tirar o foco dele, e o jogo é pausado (congelado e sem som). Escolha continuar, voltar à biblioteca, fechar, forçar fechamento, suspender, reiniciar ou desligar. O controle passa a ser lido também em segundo plano (Raw Input), o que faz o atalho funcionar no Modo Xbox. Ao voltar para o launcher durante o jogo, ele também é pausado, e o botão vira Continuar.
- Atualizações de jogos da Steam: o launcher avisa quando um jogo tem atualização na fila da Steam e o botão Atualizar pede à Steam para começar, com o andamento em Downloads.
- **Aviso de atualização no card:** jogos com atualização pendente (Steam, Epic, GOG) mostram a etiqueta "Atualização disponível" no card da Home e da Biblioteca; atualiza sozinha quando a checagem muda.
- **Quick Resume (como no Scarlett):** ao voltar para o launcher o jogo é pausado (congelado, mudo e com a memória tirada da RAM). A Home ganha a faixa **Jogos abertos** com os jogos abertos/pausados (etiquetas "Aberto"/"Pausado"); um clique acorda o jogo e traz a janela para frente (espera a janela responder). Jogos com anti-cheat (EasyAntiCheat/BattlEye) só são silenciados. Com pouca memória (< 10 GB livres) ao abrir outro jogo, o pausado mais antigo é fechado.
- **Atualizar jogo da Steam:** o botão agora abre a Steam já na página do jogo (`steam://nav/games/details/ID`), onde fica o botão Atualizar. Pausa do jogo registra cada etapa em `xbox-mode.log` e não trava mais esperando mais de 8 s.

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
