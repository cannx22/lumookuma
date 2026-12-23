using System.Threading.Channels;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace Lumo.Core.Email;

public sealed record EmailMessage(string To, string Subject, string Text);

public interface IEmailSender
{
    bool IsConfigured { get; }
    void Enqueue(EmailMessage message);
}

public sealed record SmtpOptions(string? Host, int Port, string? UserName, string? Password, string? From);

/// <summary>Sistem e-postaları kuyruğa alınır; SMTP yavaşlığı isteği bekletmez.</summary>
public sealed class SmtpEmailSender(SmtpOptions options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly Channel<EmailMessage> _queue = Channel.CreateBounded<EmailMessage>(500);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Host) && !string.IsNullOrWhiteSpace(options.From);

    public void Enqueue(EmailMessage message)
    {
        if (!IsConfigured) logger.LogWarning("SMTP ayarlı değil, e-posta gönderilmedi: {Subject}", message.Subject);
        else if (!_queue.Writer.TryWrite(message)) logger.LogError("E-posta kuyruğu dolu: {Subject}", message.Subject);
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await foreach (var m in _queue.Reader.ReadAllAsync(ct))
        {
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    await SendAsync(m, ct);
                    break;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    logger.LogError(ex, "E-posta gönderilemedi ({Attempt}/3): {Subject}", attempt, m.Subject);
                    if (attempt < 3) await Task.Delay(TimeSpan.FromSeconds(5 * attempt), ct);
                }
            }
        }
    }

    private async Task SendAsync(EmailMessage m, CancellationToken ct)
    {
        var mime = new MimeMessage { Subject = m.Subject, Body = new TextPart("plain") { Text = m.Text } };
        mime.From.Add(MailboxAddress.Parse(options.From!));
        mime.To.Add(MailboxAddress.Parse(m.To));
        using var client = new SmtpClient { Timeout = 30_000 };
        await client.ConnectAsync(options.Host!, options.Port, SecureSocketOptions.Auto, ct);
        if (!string.IsNullOrEmpty(options.UserName)) await client.AuthenticateAsync(options.UserName, options.Password ?? "", ct);
        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(true, ct);
    }
}
