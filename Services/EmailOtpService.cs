using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace ARATDAR.Services
{
    public class SmtpSettings
    {
        public string Host { get; set; } = "smtp.gmail.com";
        public int Port { get; set; } = 587;
        public string SenderEmail { get; set; } = string.Empty;
        public string SenderName { get; set; } = "আড়তদার (ARATDAR)";
        public string AppPassword { get; set; } = string.Empty;
        public bool EnableSsl { get; set; } = true;
    }

    public interface IEmailOtpService
    {
        Task SendOtpAsync(string toEmail, string otpCode);
    }

    public class EmailOtpService : IEmailOtpService
    {
        private readonly SmtpSettings _smtp;
        private readonly ILogger<EmailOtpService> _logger;

        public EmailOtpService(IOptions<SmtpSettings> smtpOptions, ILogger<EmailOtpService> logger)
        {
            _smtp = smtpOptions.Value;
            _logger = logger;
        }

        public async Task SendOtpAsync(string toEmail, string otpCode)
        {
            // SMTP কনফিগার করা না থাকলে ডেভেলপমেন্টে কনসোলে লগ দেখাবে
            if (string.IsNullOrWhiteSpace(_smtp.Host) || string.IsNullOrWhiteSpace(_smtp.SenderEmail))
            {
                _logger.LogInformation("DEV OTP for {Email}: {Otp}", toEmail, otpCode);
                return;
            }

            using var client = new SmtpClient(_smtp.Host, _smtp.Port)
            {
                Credentials = new NetworkCredential(_smtp.SenderEmail, _smtp.AppPassword),
                EnableSsl = _smtp.EnableSsl
            };

            var mailMessage = new MailMessage
            {
                From = new MailAddress(_smtp.SenderEmail, _smtp.SenderName),
                Subject = "আড়তদার (ARATDAR) - ইমেইল ভেরিফিকেশন OTP",
                Body = $@"
                    <div style='font-family:sans-serif;line-height:1.6'>
                        <h3>আড়তদার অ্যাকাউন্ট ভেরিফিকেশন</h3>
                        <p>আপনার ইমেইল যাচাই করার জন্য নিচের ৬ ডিজিটের OTP কোডটি ব্যবহার করুন:</p>
                        <h2 style='letter-spacing:4px;color:#1b8356'>{otpCode}</h2>
                        <p>এই কোডটি ১০ মিনিট পর্যন্ত সক্রিয় থাকবে।</p>
                    </div>",
                IsBodyHtml = true
            };

            mailMessage.To.Add(toEmail);
            await client.SendMailAsync(mailMessage);
        }
    }
}