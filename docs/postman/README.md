# Postman collection — API Aggregator

Import these two files into Postman to exercise every endpoint:

| File | What it is |
|------|------------|
| `ApiAggregator.postman_collection.json` | The collection: Auth, Aggregate (Search + Location), Stats, and the public Health / Welcome routes. |
| `ApiAggregator-Local.postman_environment.json` | A local environment with `baseUrl`, `username`, `password`, and `accessToken`. |

## Setup

1. **Import** both files (Postman → *Import*), then select the **API Aggregator - Local**
   environment (top-right).
2. Fill in the environment's `password` (and `username` if not `alice`) to match a user you
   configured via `dotnet user-secrets` (see the root `README.md` / `configuration-guide.md`).
   Adjust `baseUrl` if you aren't on the default `https://localhost:7017`.
3. Start the service: `dotnet run --project src/ApiAggregator.Api`.

## Running

1. Run **Auth › Get token** once. Its test script saves the issued JWT into the environment's
   `accessToken` variable.
2. Run any other request. The collection uses **collection-level bearer auth** bound to
   `{{accessToken}}`, so the token is attached automatically — only **Get token**, **Health** and
   **Welcome page** are no-auth.

Each request includes test scripts asserting the status code and the key response fields, so you
can also run the whole collection with the Postman **Collection Runner** or the Newman CLI.

> **TLS note:** the default `baseUrl` is HTTPS with the ASP.NET Core dev certificate. If Postman
> rejects it, either turn off *Settings → SSL certificate verification*, or point `baseUrl` at the
> HTTP endpoint `http://localhost:5132`.
