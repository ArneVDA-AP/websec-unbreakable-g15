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

public record SentView(
    Guid Id,
    string Recipient,
    string RecipientLabel,
    DateTime SentAt);

public record UserView(string Sub, string Label);
