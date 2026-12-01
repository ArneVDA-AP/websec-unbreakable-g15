using System.ComponentModel.DataAnnotations;

namespace Unbreakable.Models;

public class OutboxEntry
{
    public const string Write = "write";
    public const string Delete = "delete";

    public long Id { get; set; }

    [Required]
    [StringLength(10)]
    public string Operation { get; set; }

    public Guid MessageId { get; set; }

    [Required]
    [StringLength(100)]
    public string Sender { get; set; }

    [Required]
    [StringLength(100)]
    public string Recipient { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ProcessedAt { get; set; }

    public int Attempts { get; set; }
}
