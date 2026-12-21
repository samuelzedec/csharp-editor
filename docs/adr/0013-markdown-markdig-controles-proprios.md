# ADR-0013 — Visualizador de Markdown com Markdig e controles Avalonia próprios

- **Status:** Aceita
- **Data:** 2026-12-21

## Contexto
A E8 da Fase 1A pede renderizar `.md` sem WebView, com blocos de código realçados por TextMate no
tema Fleet Dark, e manda avaliar o `Markdown.Avalonia` antes de escrever controles próprios. A App é
NativeAOT, então tudo precisa ser compatível com trim e AOT, sem reflection.

## Decisão
- Parsing com **Markdig 1.8.0** (BSD-2-Clause, sem dependências no `net10.0`, assembly marcado como
  compatível com trim/AOT), com as extensões de tabelas (GFM) e listas de tarefas.
- O Markdig produz um **modelo de blocos próprio** (título, parágrafo, lista, citação, tabela, código,
  imagem, linha), com a linha de origem de cada bloco; o parsing roda fora da UI thread.
- A UI monta **controles Avalonia** a partir desse modelo; blocos de código são tokenizados pelo
  TextMateSharp com o mesmo registro de gramáticas e tema do editor.

## Alternativas consideradas
- `Markdown.Avalonia` 12.0.2 (MIT) — realça código pelo `xshd` do AvaloniaEdit, não por TextMate
  (o tema Fleet Dark não se aplica); tem parser próprio; puxa `ColorDocument.Avalonia` e
  `ColorTextBlock.Avalonia`; o assembly não se declara compatível com trim/AOT.
- WebView com HTML gerado — fora da regra de UI leve e sem WebView da spec.

## Consequências
- Mais código nosso (controles e estilos), mas com controle total sobre tema, rolagem sincronizada e
  links que abrem no editor.
- Recursos não cobertos pelo modelo (Mermaid, HTML embutido) aparecem como bloco de código até uma
  fase futura.
- Atualizar o Markdig exige rodar os testes do modelo de blocos.
