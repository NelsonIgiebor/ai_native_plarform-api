namespace UppaFederation.Portal.Interfaces;

public interface IAuthService
{
    Task<LoginRespondDto> VerifyOtpAsync(UserOtpVerificationDto request);  
}
