namespace Unbreakable.Models;

public record MessageView(
    Guid Id,
    string Sender,
    string SenderLabel,
    string Recipient,
    string RecipientLabel,
    string Subject,
    string Body,
    DateTime SentAt,
    int KeyLine,
    string Mac);

public record UserView(string Sub, string Label);
