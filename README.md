<p align="center"><img src="src/Giro/Assets/giro.png" width="96" alt="Giro"></p>

<h1 align="center">Giro</h1>
<p align="center">Conversor de arquivos em círculo para o Windows 10 e 11. Arraste, escolha, pronto.</p>

<p align="center"><img src="docs/telas/circulo.jpg" width="900" alt="Giro: o círculo aparece ao arrastar um arquivo na área de trabalho"></p>

## Telas

<table>
<tr>
<td width="50%"><img src="docs/telas/recursos.jpg" alt="Pasta Recursos"><br><b>Recursos</b>: legenda, transcrever, comprimir e melhorar o áudio de um vídeo. As setas passam a página.</td>
<td width="50%"><img src="docs/telas/outros.jpg" alt="Outros"><br><b>Outros</b>: todas as opções com pesquisa. A estrela fixa um formato nos favoritos do círculo.</td>
</tr>
<tr>
<td width="50%"><img src="docs/telas/pronto.jpg" alt="Transcrição pronta"><br><b>Transcrever</b>: um áudio do WhatsApp vira texto, salvo ao lado do original.</td>
<td width="50%"><img src="docs/telas/configuracoes.jpg" alt="Configurações"><br><b>Configurações</b>: abrir só na área de trabalho, iniciar com o Windows e atualizações.</td>
</tr>
</table>

<sub>Imagens com dados fictícios.</sub>

## Como funciona

Arraste um arquivo (PDF, imagem, Word, Excel, vídeo...) na área de trabalho e um círculo aparece em volta do cursor.
No meio fica o seu arquivo, em volta ficam os 4 formatos favoritos. Solte o arquivo em cima do formato que você quer e o Giro converte na hora, salvando ao lado do original.

Em **Outros** você pesquisa todos os formatos e vê quais são compatíveis com o seu arquivo. A estrela fixa um formato nos favoritos do círculo.

Tudo funciona **offline**: nenhum arquivo sai do seu computador.

## Baixar

Baixe o instalador mais novo em **[Releases](../../releases/latest)** (`Giro-Instalador-X.Y.Z.exe`) e abra.
O Giro fica na bandeja do Windows, abre junto com o Windows e se atualiza sozinho quando sai uma versão nova.

## O que ele converte

| Arquivo | Vira |
|---|---|
| PDF | Word, Excel, imagens (PNG, JPG, BMP, GIF, TIFF), texto, HTML |
| Imagens (PNG, JPG, WEBP, HEIC, BMP, GIF, TIFF, ICO, AVIF) | outro formato de imagem, ícone, PDF, texto (lê o texto da imagem) |
| Word, Excel, PowerPoint | PDF, imagens e outros formatos do Office (precisa do Microsoft Office instalado) |
| Texto (TXT, MD, JSON, XML, HTML) | PDF, Word, HTML, imagens |
| Vídeos (MP4, MKV, AVI, MOV, WMV, WEBM, MPG, M4V, 3GP, TS) | MP4, WMV, AVI, ou só o áudio (MP3, M4A, WAV) |
| Áudios (MP3, WAV, M4A, WMA, AAC, FLAC) | MP3, M4A, WAV |
| Vários PDFs ou imagens | um PDF só |

## Notas de atualização

Veja o [CHANGELOG.md](CHANGELOG.md) ou, no Giro, **Outros > engrenagem > Notas de atualização**.

## Para quem programa

- C# / WPF, .NET 10 (`src/Giro`)
- Instalador com NSIS (`installer/giro.nsi`)
- `./build.sh` gera `publish/Giro.exe` e `installer/Giro-Instalador-X.Y.Z.exe` (precisa do .NET SDK 10 e do `makensis`)

Bibliotecas: [PdfPig](https://github.com/UglyToad/PdfPig), [Open XML SDK](https://github.com/dotnet/Open-XML-SDK), [Whisper.net](https://github.com/sandrohanea/whisper.net), [Concentus](https://github.com/lostromb/concentus), [ImageSharp](https://github.com/SixLabors/ImageSharp). Vídeo, áudio, leitura de texto em imagens e páginas de PDF usam recursos do próprio Windows.

## Licença

[MIT](LICENSE)
