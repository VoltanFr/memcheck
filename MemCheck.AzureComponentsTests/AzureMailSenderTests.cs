using Azure;
using Azure.Communication.Email;
using MemCheck.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace MemCheck.AzureComponents;

[TestClass]
public sealed class AzureMailSenderTests
{
    private readonly List<EmailMessage> messages = new();
    private readonly MemCheckEmailAddress user = new("user@example.org", "User");
    private const string Shared = "shared@example.org";

    private AzureMailSender CreateSender(EmailSendStatus status)
    {
        var operation = new Mock<EmailSendOperation>();
        operation.SetupGet(o => o.HasValue).Returns(true);
        operation.SetupGet(o => o.Value).Returns(EmailModelFactory.EmailSendResult("id", status));
        var client = new Mock<EmailClient>();
        client.Setup(c => c.SendAsync(WaitUntil.Completed, It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<WaitUntil, EmailMessage, CancellationToken>((_, message, _) => messages.Add(message))
            .ReturnsAsync(operation.Object);
        return new AzureMailSender(client.Object, Shared);
    }

    [TestMethod]
    public async Task AuthenticationSendsSeparateGenericNotice()
    {
        await CreateSender(EmailSendStatus.Succeeded).SendAuthenticationAsync(user, "private subject", "private link");
        Assert.HasCount(2, messages);
        Assert.AreEqual(user.Address, messages[0].Recipients.To[0].Address);
        Assert.IsEmpty(messages[0].Recipients.BCC);
        Assert.IsEmpty(messages[0].Recipients.CC);
        Assert.AreEqual("private link", messages[0].Content.Html);
        var notice = messages[1];
        Assert.AreEqual(Shared, notice.Recipients.To[0].Address);
        Assert.AreEqual("MemCheck authentication", notice.Content.Subject);
        Assert.AreEqual("An authentication message was sent to a user.", notice.Content.Html);
        Assert.AreEqual(notice.Content.Html, notice.Content.PlainText);
    }

    [TestMethod]
    public async Task FailedAuthenticationMailHasNoSuccessNotice()
    {
        var sender = CreateSender(EmailSendStatus.Failed);
        await Assert.ThrowsExactlyAsync<RequestFailedException>(() => sender.SendAuthenticationAsync(user, "subject", "link"));
        Assert.HasCount(1, messages);
    }

    [TestMethod]
    public async Task OrdinaryMailKeepsBlindCopy()
    {
        await CreateSender(EmailSendStatus.Succeeded).SendAsync(user, "subject", "body");
        Assert.HasCount(1, messages);
        Assert.AreEqual(Shared, messages[0].Recipients.BCC[0].Address);
    }
}
