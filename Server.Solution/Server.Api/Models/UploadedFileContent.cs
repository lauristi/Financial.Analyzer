namespace Server.Api.Models
{
    /// <summary>
    /// Abstração leve de arquivo enviado para desacoplar a camada de Orquestração e Serviços
    /// de <see cref="Microsoft.AspNetCore.Http.IFormFile"/>, facilitando testes unitários.
    /// </summary>
    public sealed class UploadedFileContent : IDisposable
    {
        public string FileName { get; }
        public Stream Content { get; }

        public UploadedFileContent(string fileName, Stream content)
        {
            FileName = fileName;
            Content = content ?? throw new ArgumentNullException(nameof(content));
        }

        public void Dispose() => Content.Dispose();
    }
}
