using Behind.Common;

using Behind.Common;

namespace Behind.Contact.Domain;

public sealed record ContactRequest(
    string FormName,
    [property: Sensible] string Recipient,
    [property: Sensible] string Name,
    [property: Sensible] string Email,
    [property: Sensible] string Subject,
    [property: Sensible] string Message,
    [property: Sensible] ContactFieldValues Fields,
    ContactDeliveryStatus DeliveryStatus)
{
    public ContactRequest(
        string formName,
        string recipient,
        string name,
        string email,
        string subject,
        string message,
        ContactFieldValues fields,
        string deliveryStatus)
        : this(formName, recipient, name, email, subject, message, fields,
            ContactStringEnum.Parse<ContactDeliveryStatus>(deliveryStatus))
    {
    }

    public Option<ContactForm> Form { get; init; }
}
