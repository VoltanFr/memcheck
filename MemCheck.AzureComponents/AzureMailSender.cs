using Azure.Communication.Email;
using Azure;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MemCheck.Domain;
using MemCheck.Basics;
using System.Linq;

namespace MemCheck.AzureComponents;

public sealed class AzureMailSender : IMemCheckMailSender
{
    #region Fields
    private readonly EmailClient emailClient;
    private readonly EmailAddress administrativeMailbox;
    #endregion
    public AzureMailSender(string connectionString, string administrativeMailbox)
        : this(new EmailClient(connectionString), administrativeMailbox)
    {
    }

    internal AzureMailSender(EmailClient client, string administrativeMailbox)
    {
        emailClient = client;
        this.administrativeMailbox = new EmailAddress(administrativeMailbox);
    }
    public async Task SendAsync(MemCheckEmailAddress recipient, string subject, string htmlMessage)
    {
        await SendAsync(recipient.AsArray(), subject, htmlMessage).ConfigureAwait(false);
    }
    public async Task SendAsync(IEnumerable<MemCheckEmailAddress> recipients, string subject, string htmlMessage)
    {
        var addresses = new EmailRecipients(recipients.Select(r => new EmailAddress(r.Address, r.DisplayName)), bcc: administrativeMailbox.AsArray());
        await DeliverAsync(addresses, subject, htmlMessage).ConfigureAwait(false);
    }

    public async Task SendAuthenticationAsync(MemCheckEmailAddress recipient, string subject, string htmlMessage)
    {
        var addresses = new EmailRecipients(new EmailAddress(recipient.Address, recipient.DisplayName).AsArray());
        await DeliverAsync(addresses, subject, htmlMessage).ConfigureAwait(false);

        // The singleton sender needs only the address after the request completes.
        _ = NotifyAdministratorAsync(recipient.Address);
    }

    private async Task NotifyAdministratorAsync(string address)
    {
        try
        {
            var notice = $"An authentication message was sent to {address}.";
            await DeliverAsync(new EmailRecipients(administrativeMailbox.AsArray()),
                "MemCheck authentication", notice, System.Net.WebUtility.HtmlEncode(notice)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            await Console.Error.WriteLineAsync("Authentication notification failed.").ConfigureAwait(false);
        }
    }

    private async Task DeliverAsync(EmailRecipients addresses, string subject, string body, string? html = null)
    {
        var content = new EmailContent(subject) { PlainText = body, Html = html ?? body };
        var message = new EmailMessage(SenderAddress.Address, addresses, content);
        var operation = await emailClient.SendAsync(WaitUntil.Completed, message).ConfigureAwait(false);
        if (!operation.HasValue || operation.Value.Status != EmailSendStatus.Succeeded)
            throw new RequestFailedException("Mail sending failed");
    }
    public MemCheckEmailAddress SenderAddress => new("DoNotReply@mnesios.com", "Don't reply");
}
