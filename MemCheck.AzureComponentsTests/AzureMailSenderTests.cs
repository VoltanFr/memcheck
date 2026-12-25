using Azure;
using Azure.Communication.Email;
using MemCheck.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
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

    private AzureMailSender CreateSender(EmailSendStatus status, bool timeoutOnNotice = false, Task? noticeDelay = null)
    {
        var operation = new Mock<EmailSendOperation>();
        operation.SetupGet(o => o.HasValue).Returns(true);
        operation.SetupGet(o => o.Value).Returns(EmailModelFactory.EmailSendResult("id", status));
        var client = new Mock<EmailClient>();
        client.Setup(c => c.SendAsync(WaitUntil.Completed, It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<WaitUntil, EmailMessage, CancellationToken>((_, message, _) =>
            {
                messages.Add(message);
                if (timeoutOnNotice && messages.Count == 2)
                    throw new OperationCanceledException();
            })
            .Returns(async () =>
            {
                if (messages.Count == 2 && noticeDelay != null)
                    await noticeDelay;
                return operation.Object;
            });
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
        Assert.AreEqual("An authentication message was sent to user@example.org.", notice.Content.Html);
        Assert.AreEqual(notice.Content.Html, notice.Content.PlainText);
    }

    [TestMethod]
    public async Task NoticeEncodesAddressOnlyInHtml()
    {
        var recipient = new MemCheckEmailAddress("a&b@example.org", "Private name");
        await CreateSender(EmailSendStatus.Succeeded).SendAuthenticationAsync(recipient, "code", "123456");
        var notice = messages[1].Content;
        Assert.AreEqual("An authentication message was sent to a&b@example.org.", notice.PlainText);
        Assert.AreEqual("An authentication message was sent to a&amp;b@example.org.", notice.Html);
    }

    [TestMethod]
    public async Task FailedAuthenticationMailHasNoSuccessNotice()
    {
        var sender = CreateSender(EmailSendStatus.Failed);
        await Assert.ThrowsExactlyAsync<RequestFailedException>(() => sender.SendAuthenticationAsync(user, "subject", "link"));
        Assert.HasCount(1, messages);
    }

    [TestMethod]
    public async Task AuthenticationCompletesWhileNoticeIsPending()
    {
        var delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sender = CreateSender(EmailSendStatus.Succeeded, noticeDelay: delay.Task);
        try
        {
            await sender.SendAuthenticationAsync(user, "code", "123456").WaitAsync(TimeSpan.FromSeconds(5));
            Assert.HasCount(2, messages);
            Assert.IsFalse(delay.Task.IsCompleted);
        }
        finally
        {
            delay.SetResult();
        }
    }

    [TestMethod]
    public async Task NoticeTimeoutDoesNotInvalidateSuccessfulCodeDelivery()
    {
        var sender = CreateSender(EmailSendStatus.Succeeded, timeoutOnNotice: true);
        await sender.SendAuthenticationAsync(user, "code", "123456");
        Assert.HasCount(2, messages);
        Assert.AreEqual("123456", messages[0].Content.PlainText);
        Assert.AreEqual("An authentication message was sent to user@example.org.", messages[1].Content.PlainText);
    }

    [TestMethod]
    public async Task OrdinaryMailKeepsBlindCopy()
    {
        await CreateSender(EmailSendStatus.Succeeded).SendAsync(user, "subject", "body");
        Assert.HasCount(1, messages);
        Assert.AreEqual(Shared, messages[0].Recipients.BCC[0].Address);
    }
}
