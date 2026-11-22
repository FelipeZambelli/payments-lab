-- Semana 2 do Tópico 1: o terminal passa a devolver o resultado do emissor.
-- Status: Pendente → Aprovada | Negada ("Confirmada" deixa de existir; as linhas antigas viram Aprovada).

ALTER TABLE dbo.Autorizacoes DROP CONSTRAINT CK_Autorizacoes_Status;

ALTER TABLE dbo.Autorizacoes ADD CodigoResposta NVARCHAR(2) NULL;
GO

EXEC sp_rename 'dbo.Autorizacoes.ConfirmadaEm', 'FinalizadaEm', 'COLUMN';
GO

UPDATE dbo.Autorizacoes
   SET Status = N'Aprovada', CodigoResposta = N'00'
 WHERE Status = N'Confirmada';

ALTER TABLE dbo.Autorizacoes ADD CONSTRAINT CK_Autorizacoes_Status
    CHECK (Status IN (N'Pendente', N'Aprovada', N'Negada'));
