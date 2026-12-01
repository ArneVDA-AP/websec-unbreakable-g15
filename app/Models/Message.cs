using System.ComponentModel.DataAnnotations;

namespace Unbreakable.Models;

public class Message
{
    public Guid Id { get; set; }

    [Required]
    [StringLength(100, MinimumLength = 2)]
    [Display(Name = "Van")]
    public string Sender { get; set; }

    [Required]
    [StringLength(100, MinimumLength = 2)]
    [Display(Name = "Aan")]
    public string Recipient { get; set; }

    [Required]
    [StringLength(100)]
    [Display(Name = "Onderwerp")]
    public string Subject { get; set; }

    [Required]
    [StringLength(2000)]
    [Display(Name = "Bericht")]
    public string Body { get; set; }

    [Display(Name = "Verzonden")]
    public DateTime SentAt { get; set; }

    [Display(Name = "Lijn")]
    public int KeyLine { get; set; }

    [Required]
    [StringLength(64)]
    [Display(Name = "MAC")]
    public string Mac { get; set; }
}
