# WildwoodComponents.Net

## Overview

.NET component library providing authentication, AI, messaging, payments, subscriptions, notifications, and more for both Blazor and Razor Pages applications. All components talk to the same WildwoodAPI backend as the JS sibling project (WildwoodComponents.JS).

Published as four NuGet packages: **WildwoodComponents.Blazor**, **WildwoodComponents.Razor**, **WildwoodComponents.Shared**, and **WildwoodComponents.WebForms** (classic ASP.NET WebForms on .NET Framework 4.8 — Authentication and Two-Factor Settings so far; the rest of the component set follows in later phases).

## Solution Structure

Solution file: `WildwoodComponents.Net.slnx`

| Project | Purpose |
|---------|---------|
| **WildwoodComponents.Shared** | Internal shared library — models, DTOs, utilities. Multi-targets `net10.0;netstandard2.0`; the netstandard leg exists for WebForms and excludes the Seeder. |
| **WildwoodComponents.Blazor** | Blazor interactive components (`.razor` + `.razor.cs`) |
| **WildwoodComponents.Razor** | Razor Pages ViewComponents (`.cs` + `.cshtml` + `.js`) |
| **WildwoodComponents.WebForms** | Classic ASP.NET WebForms controls, **net48** (`.cs` + `.ascx` + `.ashx` shipped as NuGet content) |
| **WildwoodComponents.WebForms.Tests** | xUnit tests for the WebForms package, **net48** (Windows-only run) |
| **WildwoodComponentsTestSuiteBlazor** | Blazor test harness app with test pages for each component |

Counts, with the rule that produces them so they stay reproducible (2026-09-19): **Blazor = 53**
(`.razor` files under `WildwoodComponents.Blazor/Components/`, 56, minus the three `*Demo.razor`
host samples — the Registration & Subscription shell, its three views and their `Parts/` are
included). **Razor = 34** (`*ViewComponent.cs` under `WildwoodComponents.Razor/Components/`; the
newest are the Registration & Subscription pricing, signup and manage ViewComponents and the
`RegistrationAndSubscription` shell). **Test suite = 26** unique `@page` routes.

### Dependency Graph

```
WildwoodComponents.Shared          (net10.0 + netstandard2.0)
  ├──► WildwoodComponents.Blazor   (net10.0)
  ├──► WildwoodComponents.Razor    (net10.0)
  └──► WildwoodComponents.WebForms (net48, resolves the netstandard2.0 leg)
         WildwoodComponentsTestSuiteBlazor ──► WildwoodComponents.Blazor
```

### WebForms rules (net48)

WebForms exists only on .NET Framework, which makes this project different from the
others in ways that are load-bearing, not incidental:

- **`.ascx` markup carries `Inherits=` and no `CodeFile`.** The runtime compiles the
  markup against a compiled base class in the assembly, so consumers build nothing.
  Never add a `CodeFile`/`CodeBehind` attribute to a shipped control.
- **Never render a `<form>` inside a control.** An `.aspx` page is already inside one
  `<form runat="server">`; HTML forbids nesting, so the browser drops the inner tag and a
  `type="submit"` button posts the host page back. Use `<div data-ww-form>` with
  `type="button"` and let `wildwood-forms.js` supply the semantics.
- **Never fork the Razor `wwwroot` assets.** The WebForms package packs the JS and CSS
  straight out of `WildwoodComponents.Razor/wwwroot`; there is one source of truth per
  file. Adding a component means adding a line to the csproj asset list.
- **Bearer tokens go on the request, never on the client.** One `HttpClient` is shared
  process-wide, so `DefaultRequestHeaders.Authorization` would leak a token across users.
  (The Razor package's `ApplyAuthorizationHeader` has this hazard; do not copy it.)
- **Write endpoint paths as interpolated strings**, matching the other stacks, so
  `scripts/parity-check.mjs` extracts the same normalised path. Concatenating an id onto a
  literal produces a different entry and a false parity signal.
- **netstandard2.0 has no `[NotNullWhen]` on `string.IsNullOrEmpty`.** Use pattern form
  (`x is null || x.Length == 0`, `x is { Length: > 0 }`) so flow analysis narrows on both
  target frameworks without suppressions.

## Build & Run

```bash
cd C:\Development\WildwoodComponents.Net\Dev
dotnet build                                                # Build all projects
dotnet run --project WildwoodComponentsTestSuiteBlazor      # Run test suite
```

## WildwoodComponents.Shared

Internal shared library — not intended for direct consumption by end users.

- **Models/**: `AppTierModels`, `WildwoodAuthModels`, `WildwoodAIModels`, `PaymentProviderModels`, `DisclaimerModels`, `FlowModels`, `TwoFactorSettingsModels`, `AccountDeletionModels` (incl. `ErasureWebhookEvent`)
- **Utilities/**: `FormatHelpers`, `TokenExpiryParser`, `SessionConstants`, `ErasureWebhookVerifier` (verify Wildwood's signed `user.erased` event in a .NET backend before erasing the app's own data for that user)

## WildwoodComponents.Blazor

### File Structure

```
WildwoodComponents.Blazor/
    Components/
        AI/                  # AIChatComponent, AIFlowComponent, AIProxyComponent
        AppTier/             # AppTierComponent ([Obsolete] -> RegistrationSubscriptionManage)
        Authentication/      # AuthenticationComponent
        Base/                # BaseWildwoodComponent (all components inherit from this)
        Disclaimer/          # DisclaimerComponent
        Messaging/           # SecureMessagingComponent
        Notifications/       # NotificationComponent, NotificationToastComponent
        Payment/             # PaymentComponent, PaymentFormComponent
        Pricing/             # PricingDisplayComponent ([Obsolete] -> RegistrationSubscriptionPricing)
        Registration/        # TokenRegistrationComponent, SignupWithSubscriptionComponent ([Obsolete] -> RegistrationSubscriptionSignup)
        RegistrationSubscription/  # RegistrationAndSubscriptionComponent (View switch) + Pricing/Signup/Manage views + Parts/
        Security/            # TwoFactorSettingsComponent
        Subscription/        # SubscriptionAdminComponent + admin panels (tier-based; legacy Subscription/Manager removed June 2026)
        Usage/               # UsageDashboardComponent, OverageSummaryComponent
    Services/                # AuthenticationService, AIService, PaymentService, etc.
    Extensions/              # ServiceCollectionExtensions (AddWildwoodComponents)
    Scripts/                 # JS interop scripts
    wwwroot/css/             # wildwood-themes.css (--ww-* CSS variables)
```

### Key Patterns

- **BaseWildwoodComponent**: All components inherit from this. Provides automatic error handling, loading state management, theme management, and safe JS interop.
- **Code-behind separation**: `.razor` files contain markup only (no `@code` blocks). All C# logic goes in `.razor.cs` code-behind files.
- **Partial class rule**: Files exceeding 900 lines must be split into partial classes by responsibility (e.g., `PaymentComponent.Validation.cs`, `PaymentComponent.EventHandlers.cs`).
- **No LINQ**: Never use LINQ methods — they cause iOS/MAUI runtime failures. Use `foreach` loops instead.

### Service Registration

```csharp
builder.Services.AddWildwoodComponents(options =>
{
    options.BaseUrl = "https://api.example.com";
    options.ApiKey = "your-api-key";
});
```

## WildwoodComponents.Razor

### File Structure

```
WildwoodComponents.Razor/
    Components/
        AIChat/              # AIChatViewComponent
        AIFlow/              # AIFlowViewComponent
        AIProxy/             # AIProxyViewComponent
        AppTier/             # AppTierViewComponent ([Obsolete] -> RegistrationSubscriptionManage),
                             #   PricingDisplayViewComponent ([Obsolete] -> RegistrationSubscriptionPricing)
        Authentication/      # AuthenticationViewComponent
        Disclaimer/          # DisclaimerViewComponent
        Messaging/           # SecureMessagingViewComponent
        Notification/        # NotificationViewComponent, NotificationToastViewComponent
        Payment/             # PaymentViewComponent, PaymentFormViewComponent
        Registration/        # TokenRegistrationViewComponent,
                             #   SignupWithSubscriptionViewComponent ([Obsolete] -> RegistrationSubscriptionSignup)
        RegistrationSubscription/  # RegistrationSubscriptionPricing + Signup + Manage ViewComponents,
                             #   the RegistrationAndSubscription shell (view= switch), and their pure decisions
        Security/            # TwoFactorSettingsViewComponent
        Subscription/Admin/  # SubscriptionAdmin ViewComponents (status, tiers, features, add-ons, limits, overrides)
        Usage/               # UsageDashboardViewComponent, OverageSummaryViewComponent
    Services/                # Server-side HTTP services (IHttpClientFactory, named client "WildwoodAPI")
    Models/                  # Razor-specific request/response models
    Extensions/              # ServiceCollectionExtensions (AddWildwoodComponentsRazor)
    Middleware/              # Cookie auth helpers
    Helpers/                 # Auth helpers
    Authentication/          # Auth infrastructure
    wwwroot/css/             # wildwood-razor-themes.css
```

### ViewComponent Architecture

Each component consists of:
- `.cs` class — server-side logic (ViewComponent)
- `Views/Default.cshtml` — Razor markup
- `.js` file — client-side interactivity (AJAX, state)
- `.css` file — styles using `--ww-*` variables

### Key Differences from Blazor

| Aspect | Blazor | Razor |
|--------|--------|-------|
| Rendering | Blazor component tree | Server-rendered HTML + JS |
| Interactivity | C# event handlers + SignalR | JavaScript AJAX calls |
| Token storage | Browser localStorage | Server-side session |
| DI approach | Reflection-based registration | Named HttpClient factory |

### Service Registration

```csharp
builder.Services.AddWildwoodComponentsRazor(options =>
{
    options.BaseUrl = "https://api.example.com";
    options.ApiKey = "your-api-key";
    options.AppId = "your-app-id";
});
```

### Usage in Razor Pages

```html
<vc:authentication app-id="my-app" />
```

## CSS Theming

Both Blazor and Razor use the same `--ww-*` CSS custom property system. A consuming app's theme override works for both libraries.

- Always use `--ww-*` variables, never hardcode colors
- Always provide fallback values: `var(--ww-primary, #0d6efd)`
- Three built-in themes: `woodland-warm` (default), `cool-blue`, `fall-colors`
- Activated via `data-theme` attribute on `<body>`

## Feature Parity

This project is one half of the WildwoodComponents ecosystem. The JS sibling (`C:\Development\WildwoodComponents.JS\Dev`) implements the same components for React, React Native, and Node.js. Both projects call the same WildwoodAPI backend.

When a component is added or modified in either project, the other must be updated to match. The sync workspace (`C:\Development\WildwoodComponents.Sync`) coordinates cross-project parity.

## Related Projects

| Project | Path |
|---------|------|
| WildwoodComponents.JS | `C:\Development\WildwoodComponents.JS\Dev` |
| WildwoodComponents.Sync | `C:\Development\WildwoodComponents.Sync` |
| WildwoodAPI (backend) | `C:\Development\WildwoodAPI\Dev\WildwoodAPI` |
