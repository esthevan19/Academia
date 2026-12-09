using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace GymManagementBLL.Services.AttachmentService
{
    public class AttachmentService : IAttachmentService
    {
        private const long MaxFileSize = 5 * 1024 * 1024;
        private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png"
        };
        private static readonly HashSet<string> AllowedFolders = new(StringComparer.OrdinalIgnoreCase)
        {
            "members", "trainers"
        };

        private readonly IWebHostEnvironment _webHost;
        private readonly ILogger<AttachmentService> _logger;

        public AttachmentService(IWebHostEnvironment webHost, ILogger<AttachmentService> logger)
        {
            _webHost = webHost;
            _logger = logger;
        }

        public string? Upload(string folderName, IFormFile file)
        {
            string? destination = null;
            try
            {
                if (file is null || file.Length <= 0 || file.Length > MaxFileSize ||
                    string.IsNullOrWhiteSpace(_webHost.WebRootPath) ||
                    string.IsNullOrWhiteSpace(folderName) ||
                    !AllowedFolders.Contains(folderName.Trim()))
                    return null;

                var extension = Path.GetExtension(file.FileName);
                if (string.IsNullOrWhiteSpace(extension) || !AllowedExtensions.Contains(extension))
                    return null;

                // Não confiar no Content-Type ou no nome enviado pelo navegador.
                // Validar assinatura real e tamanho efetivamente lido antes de gravar.
                using var buffer = new MemoryStream();
                using (var input = file.OpenReadStream())
                    input.CopyTo(buffer);

                if (buffer.Length <= 0 || buffer.Length > MaxFileSize || buffer.Length != file.Length)
                    return null;

                var bytes = buffer.GetBuffer();
                if (!HasValidSignature(extension, bytes.AsSpan(0, (int)Math.Min(buffer.Length, 8))))
                    return null;

                var imagesRoot = Path.GetFullPath(Path.Combine(_webHost.WebRootPath, "images"));
                var folderPath = Path.GetFullPath(Path.Combine(imagesRoot, folderName.Trim()));
                if (!IsWithinDirectory(imagesRoot, folderPath))
                    return null;

                Directory.CreateDirectory(folderPath);
                var fileName = $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
                destination = Path.GetFullPath(Path.Combine(folderPath, fileName));
                if (!IsWithinDirectory(folderPath, destination))
                    return null;

                buffer.Position = 0;
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    buffer.CopyTo(output);

                return fileName;
            }
            catch (Exception exception)
            {
                if (destination is not null)
                {
                    try { if (File.Exists(destination)) File.Delete(destination); }
                    catch (Exception cleanupException)
                    {
                        _logger.LogWarning(cleanupException, "Não foi possível limpar arquivo parcial de upload.");
                    }
                }

                _logger.LogError(exception, "Falha ao salvar imagem de perfil na pasta {Folder}.", folderName);
                return null;
            }
        }

        public bool Delete(string fileName, string folderName)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(_webHost.WebRootPath) ||
                    string.IsNullOrWhiteSpace(fileName) ||
                    string.IsNullOrWhiteSpace(folderName) ||
                    !AllowedFolders.Contains(folderName.Trim()) ||
                    !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal) ||
                    !AllowedExtensions.Contains(Path.GetExtension(fileName)))
                    return false;

                var imagesRoot = Path.GetFullPath(Path.Combine(_webHost.WebRootPath, "images"));
                var folderPath = Path.GetFullPath(Path.Combine(imagesRoot, folderName.Trim()));
                var fullPath = Path.GetFullPath(Path.Combine(folderPath, fileName));
                if (!IsWithinDirectory(imagesRoot, folderPath) || !IsWithinDirectory(folderPath, fullPath))
                    return false;

                if (!File.Exists(fullPath))
                    return false;

                File.Delete(fullPath);
                return true;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Falha ao excluir imagem de perfil.");
                return false;
            }
        }

        private static bool HasValidSignature(string extension, ReadOnlySpan<byte> header)
        {
            if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
                return header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;

            return extension.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
                   header.Length >= 8 &&
                   header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
                   header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A;
        }

        private static bool IsWithinDirectory(string root, string candidate)
        {
            var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) +
                                 Path.DirectorySeparatorChar;
            var normalizedCandidate = Path.GetFullPath(candidate);
            return normalizedCandidate.StartsWith(normalizedRoot,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
    }
}
