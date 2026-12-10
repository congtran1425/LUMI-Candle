using System.Net.Mail;
using LUMI_Candle.Data;
using LUMI_Candle.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LUMI_Candle.Services;

public sealed class ContactRequestConflictException() :
    InvalidOperationException("Mã yêu cầu đã được sử dụng cho một lời nhắn khác.");

public sealed class CustomerCommunicationStore(ApplicationDbContext db, TimeProvider clock)
{
    public async Task AddMessageAsync(ContactRequest request, CancellationToken cancellationToken)
    {
        var email = ValidateEmail(request.Email);
        var name = request.FullName.Trim();
        var message = request.Message.Trim();
        if (request.RequestId == Guid.Empty || name.Length is < 1 or > 100 ||
            message.Length is < 1 or > 2000 || !ContactTopics.Labels.ContainsKey(request.Topic))
        {
            throw new ArgumentException("Kiểm tra họ tên, chủ đề và nội dung lời nhắn.");
        }

        var entry = new ContactMessage(request.RequestId, name, email, request.Topic, message, clock.GetUtcNow());
        var saved = db.ContactMessages.Add(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsDuplicateKey(exception))
        {
            var previous = await db.ContactMessages.AsNoTracking()
                .SingleAsync(item => item.RequestId == entry.RequestId, cancellationToken);
            if (previous != (entry with { ReceivedAt = previous.ReceivedAt }))
                throw new ContactRequestConflictException();
        }
        finally
        {
            saved.State = EntityState.Detached;
        }
    }

    public async Task SubscribeAsync(string address, CancellationToken cancellationToken)
    {
        var email = ValidateEmail(address);
        var saved = db.NewsletterSubscriptions.Add(new NewsletterSubscription(email.ToUpperInvariant(), email, clock.GetUtcNow()));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsDuplicateKey(exception))
        {
            // The same email is already subscribed.
        }
        finally
        {
            saved.State = EntityState.Detached;
        }
    }

    public async Task<CustomerInbox> GetInboxAsync(CancellationToken cancellationToken)
    {
        var messages = await db.ContactMessages.AsNoTracking().OrderByDescending(x => x.ReceivedAt)
            .ThenBy(x => x.RequestId).ToListAsync(cancellationToken);
        var subscriptions = await db.NewsletterSubscriptions.AsNoTracking().OrderByDescending(x => x.RegisteredAt)
            .ThenBy(x => x.EmailKey).ToListAsync(cancellationToken);
        return new CustomerInbox(messages, subscriptions);
    }

    private static string ValidateEmail(string address)
    {
        var email = address.Trim();
        if (email.Length > 254 || email.Any(char.IsWhiteSpace) ||
            !MailAddress.TryCreate(email, out var parsed) || !parsed.Address.Equals(email, StringComparison.Ordinal))
        {
            throw new ArgumentException("Vui lòng nhập một địa chỉ email hợp lệ.");
        }
        return email;
    }

    private static bool IsDuplicateKey(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
