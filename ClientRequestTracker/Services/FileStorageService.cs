using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;

namespace ClientRequestTracker.Services
{
    public class AttachmentOptions
    {
        /// <summary>Largest request that an upload action reads: five files of the default size, plus the form fields.</summary>
        public const long MaxUploadRequestBytes = 105 * 1024 * 1024;

        /// <summary>Folder for uploaded files. Relative paths are resolved from the content root. Keep OUTSIDE wwwroot.</summary>
        public string StoragePath { get; set; } = "App_Data/attachments";
        public long MaxFileSizeBytes { get; set; } = 20 * 1024 * 1024;
        public string[] AllowedExtensions { get; set; } =
        {
            ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".txt", ".csv", ".log",
            ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".zip", ".msg", ".eml", ".json", ".xml"
        };
    }

    /// <summary>File details that the app works out itself, because the browser can send anything.</summary>
    public static class AttachmentFile
    {
        private const int MaxNameLength = 200; // dbo.RequestAttachments.FileName holds 260
        private static readonly FileExtensionContentTypeProvider Types = new();

        /// <summary>The name without folders or control characters, shortened if needed. The extension is kept.</summary>
        public static string Name(string? fileName)
        {
            var name = Text.OneLine(Path.GetFileName(fileName));
            if (name.Length <= MaxNameLength) return name;
            var ext = Path.GetExtension(name);
            return ext.Length > 20 ? name[..MaxNameLength] : name[..(MaxNameLength - ext.Length)] + ext;
        }

        public static string ContentType(string fileName) =>
            Types.TryGetContentType(fileName, out var type) ? type : "application/octet-stream";
    }

    public interface IFileStorage
    {
        string? Validate(IFormFile file);
        Task<string> SaveAsync(int requestId, IFormFile file, CancellationToken ct = default);
        Stream? OpenRead(int requestId, string storedFileName);
        void Delete(int requestId, string storedFileName);
    }

    public sealed class LocalFileStorage : IFileStorage
    {
        private readonly AttachmentOptions _options;
        private readonly string _root;

        public LocalFileStorage(IOptions<AttachmentOptions> options, IWebHostEnvironment env)
        {
            _options = options.Value;
            _root = Path.IsPathRooted(_options.StoragePath)
                ? _options.StoragePath
                : Path.Combine(env.ContentRootPath, _options.StoragePath);
            Directory.CreateDirectory(_root);
        }

        public string? Validate(IFormFile file)
        {
            var name = AttachmentFile.Name(file.FileName);
            if (file.Length == 0) return $"'{name}' is empty.";
            if (file.Length > _options.MaxFileSizeBytes)
                return $"'{name}' exceeds the {Text.FileSize(_options.MaxFileSizeBytes)} limit.";
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!_options.AllowedExtensions.Contains(ext))
                return $"'{name}' has a file type that is not allowed.";
            return null;
        }

        public async Task<string> SaveAsync(int requestId, IFormFile file, CancellationToken ct = default)
        {
            var dir = Path.Combine(_root, requestId.ToString());
            Directory.CreateDirectory(dir);
            // Never trust the client file name for storage; it is only kept as metadata.
            var stored = $"{Guid.NewGuid():N}{Path.GetExtension(file.FileName).ToLowerInvariant()}";
            await using var fs = new FileStream(Path.Combine(dir, stored), FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await file.CopyToAsync(fs, ct);
            return stored;
        }

        public Stream? OpenRead(int requestId, string storedFileName)
        {
            var path = SafePath(requestId, storedFileName);
            return path != null && File.Exists(path)
                ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true)
                : null;
        }

        public void Delete(int requestId, string storedFileName)
        {
            var path = SafePath(requestId, storedFileName);
            if (path != null && File.Exists(path)) File.Delete(path);
        }

        private string? SafePath(int requestId, string storedFileName)
        {
            var name = Path.GetFileName(storedFileName);
            if (string.IsNullOrEmpty(name) || name != storedFileName) return null;
            return Path.Combine(_root, requestId.ToString(), name);
        }
    }
}
