using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SistemaVendas.Infrastructure.Dados.Migracoes
{
    /// <inheritdoc />
    public partial class AssistenteDeConfiguracao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "assistente_concluido_em",
                table: "loja",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "assistente_confirmados",
                table: "loja",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<List<string>>(
                name: "assistente_pulados",
                table: "loja",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            // Lojas de antes do assistente (ECS Fish, demo e as já cadastradas) não precisam do passo a passo.
            migrationBuilder.Sql("UPDATE loja SET assistente_concluido_em = now();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "assistente_concluido_em",
                table: "loja");

            migrationBuilder.DropColumn(
                name: "assistente_confirmados",
                table: "loja");

            migrationBuilder.DropColumn(
                name: "assistente_pulados",
                table: "loja");
        }
    }
}
