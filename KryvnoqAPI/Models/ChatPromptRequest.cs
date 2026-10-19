namespace KryvnoqAPI.Models;

public sealed class ChatPromptRequest
{
    public string Message { get; set; } = "";
    public List<ChatTurn> History { get; set; } = [];
    public int? VulnerabilityId { get; set; }
}
