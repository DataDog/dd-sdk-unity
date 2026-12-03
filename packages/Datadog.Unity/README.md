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

The SDK initializes automatically by default. To customize settings synchronously,
click **New** beside **Configuration Script** in **Project Settings > Datadog**.
Choose a name and runtime scripts folder. Unity compiles the generated subclass,
then the SDK creates an asset beside it and assigns it automatically. Edit its
`Configure` method to set runtime options.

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

To control initialization timing, leave **Enable Datadog** selected and disable
**Automatically Initialize**. Complete asynchronous configuration work, then call
`DatadogSdk.Initialize` on the Unity main thread, from `AfterAssembliesLoaded` or later:

```csharp
DatadogSdk.Initialize(options =>
{
    options.Site = DatadogSite.Ap1;
    options.Env = "production";
});
```

Initialization copies the settings asset, runs its configuration script, and then
runs the supplied callback. The callback takes precedence. Changes affect the
runtime copy, including host and header lists; they do not modify the asset.
Callbacks must complete synchronously. Without an asset, manual initialization
uses SDK defaults; supply a client token and, if enabling RUM, an application ID.

Build integration and symbol output remain controlled by the settings asset.
A disabled settings asset keeps the integration disabled. Activity before
initialization is not monitored.

Duplicate initialization calls log a warning and preserve the active SDK.
Initialization errors are logged.

## Contributing

Pull requests are welcome. First, open an issue to discuss what you would like to change.

For more information, read the [Contributing guidelines](https://github.com/DataDog/dd-sdk-unity/blob/develop/CONTRIBUTING.md).

## License

For more information, see [Apache License, v2.0](https://github.com/DataDog/dd-sdk-unity/blob/develop/LICENSE).
