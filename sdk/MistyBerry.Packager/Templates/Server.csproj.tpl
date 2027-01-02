<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <AssemblyName>__APP_ID__-server</AssemblyName>
    <RootNamespace>MistyBerry.Sample</RootNamespace>
    <PublishAot>true</PublishAot>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <GenerateDocumentationFile>true</GenerateDocumentationFile>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
    <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>
    <RestorePackagesPath>$(MSBuildProjectDirectory)/obj/packages</RestorePackagesPath>
    <RestoreAdditionalProjectSources>$(MSBuildProjectDirectory)/vendor</RestoreAdditionalProjectSources>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="MistyBerry.AppSdk" Version="__APP_SDK_VERSION__" />__SQLITE_PROJECT_ITEMS__
  </ItemGroup>
</Project>
