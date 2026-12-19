#:package Aspire.Hosting.AppHost@17.0.2
#:package Aspire.Hosting.Dotnet@17.0.2

var builder = DistributedApplication.CreateBuilder(args);

// The aspireify skill will wire up your projects here.

var issuer = builder.AddDotnetProject("issuer", "../src/AgenticPaymentLab.Issuer/")
    .WithHttpHealthCheck("/health");

var cardnetwork = builder.AddDotnetProject("cardnetwork", "../src/AgenticPaymentLab.CardNetwork/")
    .WithHttpHealthCheck("/health");

var gateway = builder.AddDotnetProject("gateway", "../src/AgenticPaymentLab.Gateway/")
    .WithHttpHealthCheck("/health");

var merchant = builder.AddDotnetProject("merchant", "../src/AgenticPaymentLab.Merchant/")
    .WithHttpHealthCheck("/health");

var agent = builder.AddDotnetProject("agent", "../src/AgenticPaymentLab.ShoppingAgent/")
    .WithHttpHealthCheck("/health");

builder.Build().Run();