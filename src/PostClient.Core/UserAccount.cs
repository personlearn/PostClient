using System.Text.Json.Serialization;

namespace PostClient.Core;

public sealed class UserAccount
{
    public string Id { get; set; } = "";
    public string Username { get; set; } = "";
    public string Role { get; set; } = "user";
    public bool Enabled { get; set; } = true;
    public string CreatedAt { get; set; } = "";
    public List<string> ProjectIds { get; set; } = [];
    public List<string> EditableProjectIds { get; set; } = [];
    public List<string> DocumentProjectIds { get; set; } = [];
    public List<string> EditableDocumentProjectIds { get; set; } = [];
    [JsonIgnore] public string PasswordHash { get; set; } = "";
    [JsonIgnore] public string TokenVersion { get; set; } = "";
}
