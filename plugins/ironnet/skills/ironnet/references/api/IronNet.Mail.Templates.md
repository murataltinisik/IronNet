<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Mail.Templates

## Registration

- `IServiceCollection AddIronNetMailTemplates(this IServiceCollection services, IConfiguration? configuration = null)`: Adds `ITemplatedMailService` and the handler of queued mails. Needs an IMailService (AddIronNetSmtpMail); QueueAsync also needs AddIronNetBackgroundJobs. Options: "IronNet:Services:MailTemplates".
