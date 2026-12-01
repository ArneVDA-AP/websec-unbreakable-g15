using System.ComponentModel.DataAnnotations;

namespace Unbreakable.Models;

public class AppUser
{
    [Key]
    [StringLength(100)]
    public string Sub { get; set; }

    [StringLength(320)]
    public string Email { get; set; }

    public DateTime UpdatedAt { get; set; }
}
