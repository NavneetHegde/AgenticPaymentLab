# Agentic Payment Lab

A hands-on lab where you build one payment app in which an AI shopping agent buys things for a user. The lab runs over five weeks. Each week adds the next layer to the same code.

## Weeks

| Week | What you build |
|------|----------------|
| **1. Card rails** | A shopping agent proves who it is with a signed identity (Web Bot Auth) and pays through gateway → card network → issuer. |
| **2. Checkout** | The same agent shops through the merchant's ACP checkout. The gateway gives it a one-time card token with spending limits. Payment still runs over Week 1's rails. |
| **3. Mandates & machine payments** | Proof of what the user approved (AP2 mandates), a second checkout standard (UCP), machine payments for paid APIs (x402), and an MCP server for the gateway. |
| **4. Real agent** | The scripted agent is replaced by a real Claude agent. Adds risk rules and a view that compares agent and human payments. |
| **5. Polish** | Spare time for polish and the write-up. |

Each week depends on the one before it, so you can't really skip a week. Each lab includes the finished code from the week before, so you can start any week from there.

## Technology stack

- **Language & runtime:** C# on .NET 11
- **Services:** ASP.NET Core web APIs with OpenAPI
- **Orchestration:** .NET Aspire (AppHost, service discovery, dashboard)
- **Resilience:** Microsoft.Extensions.Http.Resilience
- **Observability:** OpenTelemetry (traces, metrics, logs over OTLP)
- **Testing:** xUnit v3 on Microsoft.Testing.Platform, Aspire.Hosting.Testing
- **Protocols (added week by week):** Web Bot Auth, ACP, AP2, UCP, x402, MCP
- **AI agent (Week 4):** Claude

## Projects

| Project | Role |
|---------|------|
| `appHost` | .NET Aspire AppHost that starts and wires up every service |
| `AgenticPaymentLab.ShoppingAgent` | The agent that shops and pays for the user |
| `AgenticPaymentLab.Merchant` | The store the agent buys from |
| `AgenticPaymentLab.Gateway` | Payment gateway |
| `AgenticPaymentLab.CardNetwork` | Card network that routes authorizations |
| `AgenticPaymentLab.Issuer` | Card issuer that approves or declines payments |
| `AgenticPaymentLab.WebBotAuth` | Signed agent identity (Web Bot Auth) |
| `AgenticPaymentLab.Contracts` | Shared request/response types |
| `AgenticPaymentLab.ServiceDefaults` | Shared Aspire defaults (telemetry, health checks, HTTP capture) |
| `tests/AgenticPaymentLab.Tests` | xUnit tests |

## Getting started

Prerequisites: the .NET 11 SDK and the [Aspire CLI](https://aspire.dev).

```bash
# Run everything (opens the Aspire dashboard)
aspire run

# Run the tests
dotnet test
```

## License

This project is licensed under the [MIT License](LICENSE).
