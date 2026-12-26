using Behind.Common;

namespace Behind.Contact.Domain;

public sealed record ContactForm(
    string Name,
    string Description,
    [property: Sensible] string Recipient,
    ContactSubjectMode SubjectMode,
    ContactSubjects Subjects,
    ContactFieldSchema Fields)
{
    public ContactForm(
        string name,
        string description,
        string recipient,
        string subjectMode,
        ContactSubjects subjects,
        ContactFieldSchema fields)
        : this(name, description, recipient, ContactStringEnum.Parse<ContactSubjectMode>(subjectMode), subjects, fields)
    {
    }
}
