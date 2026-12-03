# Datadog Unity

## Overview

The Datadog Unity SDK supports Real User Monitoring (RUM), logging, and crash reporting for Android and iOS apps built on Unity.

[//]: # (Repo Note)

## Install via OpenUPM

The Datadog Unity SDK is available on the [OpenUPM registry](https://openupm.com/packages/com.datadoghq.unity/). You can install it using the `openupm` command line tool.

```bash
openupm add com.datadoghq.unity
```

## Manual Installation

1. Add the Datadog SDK Unity package from its Git URL at [https://github.com/DataDog/unity-package](https://github.com/DataDog/unity-package). The package url is `https://github.com/DataDog/unity-package.git`.

2. Configure your project to use [Gradle templates](https://docs.unity3d.com/Manual/gradle-templates.html), and enable both `Custom Main Template` and `Custom Gradle Properties Template`.

3. If you build and receive `Duplicate class` errors (common in Unity 2022.x), add the following block in the `dependencies` block in your `mainTemplate.gradle`:

   ```groovy
   constraints {
        implementation("org.jetbrains.kotlin:kotlin-stdlib-jdk8:1.8.0") {
            because("kotlin-stdlib-jdk8 is now a part of kotlin-stdlib")
        }
   }
   ```

## Additional Setup and Documentation

For further instructions on how to set up the Datadog SDK, refer to the [RUM Unity Monitoring Setup documentation](https://docs.datadoghq.com/real_user_monitoring/mobile_and_tv_monitoring/setup/unity/).

## Runtime configuration

The SDK initializes automatically by default. To set options in code before
automatic initialization, create a configuration script:

1. In **Project Settings > Datadog**, click **New** next to **Configuration Asset**.
2. Enter a class name and choose a runtime scripts folder. The default is
   `Assets/Scripts`. The script must not belong to an Editor-only assembly. After
   Unity compiles the generated class, the SDK creates a configuration asset beside
   `DatadogSettings.asset` and assigns it automatically.
3. Edit the generated class's `Configure` method to set runtime options:

```csharp
using Datadog.Unity;

public class GameDatadogConfiguration : DatadogOptionsConfiguration
{
    public override void Configure(DatadogConfigurationOptions options)
    {
        options.Site = DatadogSite.Ap1;
        options.Env = "production";
    }
}
```

To control when the SDK initializes, keep **Enable Datadog** selected and clear
**Automatically Initialize**. The SDK doesn't capture activity that occurs before
initialization. After any asynchronous configuration work finishes, call
`DatadogSdk.Initialize` on the Unity main thread, during or after the
`RuntimeInitializeLoadType.AfterAssembliesLoaded` phase:

```csharp
DatadogSdk.Initialize(options =>
{
    options.Site = DatadogSite.Ap1;
    options.Env = "production";
});
```

`DatadogSdk.Initialize` applies settings in this order:

1. Copies the settings asset.
2. Runs the asset's configuration script, if one is assigned.
3. Runs the callback passed to `Initialize`. Values set in the callback override
   values set by the configuration script.

Changes apply only to the runtime copy, including host and header lists. The
settings asset isn't modified. The configuration script and the callback must
both complete synchronously.

If there is no settings asset, manual initialization uses SDK defaults. In that
case, set a client token in the callback, and set an application ID if you enable
RUM.

The settings asset still controls build integration and symbol file output. If
**Enable Datadog** is cleared in the settings asset, calling `DatadogSdk.Initialize`
doesn't enable the SDK.

Duplicate initialization calls log a warning and preserve the active SDK.
Initialization errors are logged.

## Contributing

Pull requests are welcome. First, open an issue to discuss what you would like to change.

For more information, read the [Contributing guidelines](https://github.com/DataDog/dd-sdk-unity/blob/develop/CONTRIBUTING.md).

## License

For more information, see [Apache License, v2.0](https://github.com/DataDog/dd-sdk-unity/blob/develop/LICENSE).
