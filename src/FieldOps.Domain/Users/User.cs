namespace FieldOps.Domain.Users;

public enum UserRole { Dispatcher = 1, Technician = 2 }

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
}
