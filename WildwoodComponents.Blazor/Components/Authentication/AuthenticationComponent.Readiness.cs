namespace WildwoodComponents.Blazor.Components.Authentication;

/// <summary>
/// Keeps the password sign-in closed until the component has finished initializing.
/// </summary>
/// <remarks>
/// Initialization loads the authentication configuration, the providers, the captcha configuration
/// and the passkey availability, each through <c>ExecuteAsync</c>, which clears the error and
/// toggles <c>IsLoading</c> around every call. On Blazor Server the form is interactive while that
/// is still running (about two seconds after the circuit connects). A Sign In click in that window
/// ran the login; the failed attempt set its error, and the next initialization step cleared it
/// again, so the user saw the password emptied and no message. A successful attempt could have its
/// loading state reset mid-flight the same way. The Sign In button is therefore disabled, and the
/// submit handlers ignore a submission, until initialization has finished.
/// <para>
/// Prerendering: the static prerender awaits <c>OnInitializedAsync</c> before it produces HTML, so
/// the flag is already set and the prerendered button is not disabled. The interactive instance is
/// a new component whose flag starts false; its button is disabled until its own initialization
/// finishes, and <c>ComponentBase</c> re-renders when <c>OnInitializedAsync</c> completes.
/// </para>
/// </remarks>
public partial class AuthenticationComponent
{
    /// <summary>
    /// True once <see cref="OnInitializedAsync"/> has finished, whether it succeeded or failed. A
    /// failed configuration load has its own message; the form must stay usable after it.
    /// </summary>
    private bool _initializationComplete;

    /// <summary>The main Sign In button is disabled: initialization is still running, or a request is.</summary>
    private bool IsSignInDisabled => !_initializationComplete || IsLoading;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        try
        {
            // The base loads the theme, then runs OnComponentInitializedAsync; it catches and reports
            // a failure of either itself.
            await base.OnInitializedAsync();
        }
        finally
        {
            // ComponentBase renders again once this task completes, which enables the button.
            _initializationComplete = true;
        }
    }
}
