# Rangu

Plataforma de refeições corporativas: convênio com restaurantes (QR code no lugar do caderno),
fechamento mensal e, na fase 2, pedidos de marmita para entrega.

## Projetos

| Projeto | O que é |
|---|---|
| `src/Rangu.Domain` | Entidades e regras (subsídio, cobrança do colaborador, código de 1 minuto do QR) |
| `src/Rangu.Infrastructure` | EF Core + PostgreSQL, registro de consumo, fechamento mensal |
| `src/Rangu.Api` | API (Minimal APIs); também serve o app do colaborador |
| `src/Rangu.App` | App do colaborador (Blazor WebAssembly, PWA) |
| `src/Rangu.Portal` | Portais do restaurante, da empresa e da administração (Blazor Web App) |
| `tests/Rangu.Tests` | Testes (os de banco sobem um Postgres no Docker) |

## Rodar localmente

Requisitos: .NET 10 SDK e Docker.

```
docker compose up -d                                              # Postgres na porta 5433
dotnet tool restore
dotnet ef database update -p src/Rangu.Infrastructure -s src/Rangu.Api
dotnet run --project src/Rangu.Api
dotnet test
```

Nova migração: `dotnet ef migrations add <Nome> -p src/Rangu.Infrastructure -s src/Rangu.Api -o Migrations`

## Regras principais (fase 1)

- A empresa cobre até `ValorSubsidio` por refeição; acima disso o colaborador paga a diferença ao restaurante, na hora.
- Um uso do subsídio por colaborador por dia (horário de Brasília), garantido por índice único no banco.
- O QR code leva um código que muda a cada minuto (TOTP); o mesmo código de 6 dígitos + matrícula serve quando a câmera falha.
- Fechamento mensal por empresa × restaurante: Aberto → Em revisão → Aprovado → Pago.
- Exportação para a folha: quanto descontar de cada colaborador (nada, valor fixo ou percentual, conforme a empresa).
