namespace ClientRequestTracker.Models
{
    public class RequestComment
    {
        public long Id { get; set; }
        public int RequestId { get; set; }
        public int UserId { get; set; }
        public string UserFullName { get; set; } = string.Empty;
        public string UserRole { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public bool IsInternal { get; set; }
        public DateTime CreatedDate { get; set; }
    }

    public class RequestHistoryEntry
    {
        public long Id { get; set; }
        public int RequestId { get; set; }
        public int? UserId { get; set; }
        public string? UserFullName { get; set; }
        public string Action { get; set; } = string.Empty;
        public string? FieldName { get; set; }
        public string? OldValue { get; set; }
        public string? NewValue { get; set; }
        public DateTime CreatedDate { get; set; }

        // Used by dashboard "recent activity"
        public string? RequestCode { get; set; }
        public string? RequestTitle { get; set; }
    }

    public class RequestAttachment
    {
        public int Id { get; set; }
        public int RequestId { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string StoredFileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = "application/octet-stream";
        public long SizeBytes { get; set; }
        public int UploadedByUserId { get; set; }
        public string? UploadedByName { get; set; }
        public DateTime UploadedDate { get; set; }
    }

    public static class HistoryActions
    {
        public const string Created = "Created";
        public const string Updated = "Updated";
        public const string StatusChanged = "Status";
        public const string Assigned = "Assigned";
        public const string Commented = "Commented";
        public const string Attached = "Attached";
        public const string AttachmentRemoved = "AttachmentRemoved";
        public const string Archived = "Archived";
        public const string Restored = "Restored";
    }
}
