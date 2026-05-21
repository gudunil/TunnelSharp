using CommunityToolkit.Mvvm.ComponentModel;

namespace TunnelSharp.Client.UI.ViewModels;

public abstract partial class ConfigViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isLoaded;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private bool _hasChanges;

    [ObservableProperty]
    private bool _hasValidationErrors;

    protected void SetStatus(string message)
    {
        StatusMessage = message;
    }

    protected void SetLoaded()
    {
        IsLoaded = true;
        IsLoading = false;
    }

    protected void SetLoading()
    {
        IsLoading = true;
        IsLoaded = false;
    }

    public virtual Task LoadAsync()
    {
        HasChanges = false;
        return Task.CompletedTask;
    }

    public virtual Task SaveAsync()
    {
        HasChanges = false;
        return Task.CompletedTask;
    }

    public virtual void Reset()
    {
        HasChanges = false;
        HasValidationErrors = false;
        StatusMessage = string.Empty;
    }
}
