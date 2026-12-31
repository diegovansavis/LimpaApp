1. A atualização agora é reconhecida pelo link direto da versão mais nova, sem a API do GitHub que travava pelo limite de requisições e escondia a atualização.
2. Ao abrir, já aberto, ao voltar para a janela, ao sair da bandeja e ao reconectar, o LimpaApp confere sozinho e mostra as notas numeradas com o botão Atualizar agora, sem botão Depois; na bandeja, o aviso é pela bandeja.
3. Ao atualizar, baixa só os arquivos novos ou alterados, confere tamanho e SHA-256, instala, reabre sozinho e, se a cópia falhar, registra o erro e mantém o download para tentar de novo sem baixar tudo.
4. O instalador pequeno também baixa pelo link direto com conferência de tamanho e SHA-256 e mostra a causa verdadeira se algo falhar; o log guarda só erros e limpa ao atualizar.
