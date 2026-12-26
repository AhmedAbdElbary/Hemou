namespace Hemou.Application.Identity.Contracts;

public interface IPrivacySettingsProvider
{
    PrivacySettingsDto GetSettings();
}
