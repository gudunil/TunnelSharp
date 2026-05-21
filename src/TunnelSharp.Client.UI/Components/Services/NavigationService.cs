namespace TunnelSharp.Client.UI.Services;

public sealed class NavigationService
{
    public event Action<string>? OnNavigate;

    private string _currentPage = "home";
    public string CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (_currentPage != value)
            {
                _currentPage = value;
                OnNavigate?.Invoke(_currentPage);
            }
        }
    }

    public void NavigateTo(string page)
    {
        CurrentPage = page.ToLowerInvariant();
    }

    public bool IsCurrentPage(string page)
    {
        return CurrentPage.Equals(page.ToLowerInvariant(), StringComparison.Ordinal);
    }
}
