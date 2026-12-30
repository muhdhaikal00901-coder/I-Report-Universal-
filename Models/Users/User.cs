using System.ComponentModel.DataAnnotations;

namespace MIS.KPI.Models.Users;

public sealed class User
{
    [Key]
    public int Id { get; set; }

    [MaxLength(100)]
    public string Username { get; set; } = "";

    [MaxLength(200)]
    public string PasswordHash { get; set; } = "";

    [MaxLength(30)]
    public string Role { get; set; } = "User";

    [MaxLength(200)]
    public string FullName { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
