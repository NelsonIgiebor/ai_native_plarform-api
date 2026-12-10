
namespace UppaFederation.Integrations.Logo.Responses.Base;

public class BaseLogoResponse<T> where T : class, new()
{
    public BaseLogoResponse()
    {
        Errors = new List<string>();
    }
    public string Message { get; set; }

    public bool IsSuccessful { get; set; }
    public int Total { get; set; }
    public int FilteredTotal { get; set; }
    /// <summary>Logo SQL Server time captured before a list query ran; pass it as ModifiedSince on the next incremental call.</summary>
    public DateTime? ServerTime { get; set; }
    public T Data { get; set; }

    public IEnumerable<T> DataList { get; set; }

    public List<string> Errors { get; set; }

    public void AddError(string error) => Errors.Add(error);
    public void AddErrorRange(IEnumerable<string> errors) => Errors.AddRange(errors);
}
