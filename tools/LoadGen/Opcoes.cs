using System.Globalization;
using Lab.Contracts;

namespace LoadGen;

/// <summary>Peso relativo de uma bandeira no sorteio (ex.: Orbita=60).</summary>
public sealed record PesoBandeira(string Bandeira, int Peso);

public sealed record Opcoes(
    int Tps,
    int Terminais,
    TimeSpan? Duracao,
    Uri Url,
    int Concorrencia,
    string Cenario,
    IReadOnlyList<PesoBandeira> Mix,
    double FracaoInvalidas)
{
    /// <summary>Cenários prontos de mix de bandeiras. "--mix" sobrescreve o mix do cenário.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<PesoBandeira>> Cenarios =
        new Dictionary<string, IReadOnlyList<PesoBandeira>>
        {
            ["uniforme"] = [new("Orbita", 25), new("Cometa", 25), new("Nebula", 25), new("Aurora", 25)],
            ["concentrado"] = [new("Orbita", 60), new("Cometa", 25), new("Nebula", 10), new("Aurora", 5)],
            ["so-orbita"] = [new("Orbita", 100)],
        };

    public const string Uso = """
        Uso: dotnet run --project tools/LoadGen -- [opções]

          --tps <n>                     transações por segundo                        (padrão 10)
          --terminais <m>               sorteia o terminalId entre 1 e m              (padrão 50)
          --duracao <seg>               para depois de <seg> segundos                 (padrão: até Ctrl+C)
          --url <url>                   URL base da Autorizador.Api                   (padrão http://localhost:8080)
          --concorrencia <n>            máximo de requisições em andamento            (padrão 100)
          --cenario <nome>              mix de bandeiras pronto                       (padrão uniforme)
                                          uniforme     25% de cada bandeira
                                          concentrado  Orbita 60, Cometa 25, Nebula 10, Aurora 5
                                          so-orbita    100% Orbita
          --mix <B=peso,...>            mix próprio; sobrescreve o do cenário         (ex.: Orbita=50,Cometa=50)
          --bandeiras-invalidas <f>     fração 0..1 com bandeira fora da lista (400)  (padrão 0)

        Bandeiras aceitas pela API: Orbita, Cometa, Nebula, Aurora.
        A taxa de negadas não é do LoadGen: vem do Worker (LAB_TAXA_NEGADA).

        Use --terminais dentro da faixa TERMINAIS do Worker: mensagens para terminais
        sem fila são descartadas pelo RabbitMQ e a autorização fica Pendente.
        """;

    public static Opcoes Interpretar(string[] args)
    {
        var opcoes = new Opcoes(Tps: 10, Terminais: 50, Duracao: null, Url: new Uri("http://localhost:8080/"),
            Concorrencia: 100, Cenario: "uniforme", Mix: Cenarios["uniforme"], FracaoInvalidas: 0);
        IReadOnlyList<PesoBandeira>? mixProprio = null;

        for (var i = 0; i < args.Length; i += 2)
        {
            var nome = args[i];
            var valor = i + 1 < args.Length ? args[i + 1] : throw new ArgumentException($"Falta o valor de {nome}.");

            switch (nome)
            {
                case "--tps": opcoes = opcoes with { Tps = Positivo(nome, valor) }; break;
                case "--terminais": opcoes = opcoes with { Terminais = Positivo(nome, valor) }; break;
                case "--duracao": opcoes = opcoes with { Duracao = TimeSpan.FromSeconds(Positivo(nome, valor)) }; break;
                case "--url": opcoes = opcoes with { Url = UrlBase(valor) }; break;
                case "--concorrencia": opcoes = opcoes with { Concorrencia = Positivo(nome, valor) }; break;
                case "--cenario": opcoes = opcoes with { Cenario = valor, Mix = MixDoCenario(valor) }; break;
                case "--mix": mixProprio = MixProprio(valor); break;
                case "--bandeiras-invalidas": opcoes = opcoes with { FracaoInvalidas = Fracao(nome, valor) }; break;
                default: throw new ArgumentException($"Opção desconhecida: {nome}");
            }
        }

        // --mix vale em qualquer ordem em relação a --cenario.
        return mixProprio is null ? opcoes : opcoes with { Cenario = "mix próprio", Mix = mixProprio };
    }

    /// <summary>Ex.: "Orbita 60%, Cometa 25%, ... | bandeiras inválidas 10%".</summary>
    public string DescreverMix()
    {
        var total = (double)Mix.Sum(p => p.Peso);
        var mix = string.Join(", ", Mix.Where(p => p.Peso > 0).Select(p => $"{p.Bandeira} {p.Peso / total:P0}"));
        return FracaoInvalidas > 0 ? $"{mix} | bandeiras inválidas {FracaoInvalidas:P0}" : mix;
    }

    private static IReadOnlyList<PesoBandeira> MixDoCenario(string valor) =>
        Cenarios.TryGetValue(valor, out var mix)
            ? mix
            : throw new ArgumentException($"--cenario desconhecido: '{valor}'. Use um de: {string.Join(", ", Cenarios.Keys)}.");

    private static IReadOnlyList<PesoBandeira> MixProprio(string valor)
    {
        var mix = new List<PesoBandeira>();
        foreach (var item in valor.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var partes = item.Split('=', StringSplitOptions.TrimEntries);
            if (partes.Length != 2 || !int.TryParse(partes[1], out var peso) || peso < 0)
                throw new ArgumentException($"--mix: item inválido '{item}' (use Bandeira=peso, peso inteiro >= 0).");
            if (!Bandeiras.TryCanonica(partes[0], out var bandeira))
                throw new ArgumentException($"--mix: bandeira não aceita '{partes[0]}' (use --bandeiras-invalidas para mandar inválidas).");
            if (mix.Any(p => p.Bandeira == bandeira))
                throw new ArgumentException($"--mix: bandeira repetida '{bandeira}'.");
            mix.Add(new(bandeira, peso));
        }

        return mix.Sum(p => p.Peso) > 0 ? mix : throw new ArgumentException("--mix: a soma dos pesos deve ser maior que zero.");
    }

    private static int Positivo(string nome, string valor) =>
        int.TryParse(valor, out var n) && n > 0 ? n : throw new ArgumentException($"{nome} deve ser um inteiro maior que zero (recebido: '{valor}').");

    private static double Fracao(string nome, string valor) =>
        double.TryParse(valor, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f is >= 0 and <= 1
            ? f
            : throw new ArgumentException($"{nome} deve estar entre 0 e 1, com ponto decimal (recebido: '{valor}').");

    private static Uri UrlBase(string valor) =>
        Uri.TryCreate(valor.EndsWith('/') ? valor : valor + "/", UriKind.Absolute, out var url) && url.Scheme is "http" or "https"
            ? url
            : throw new ArgumentException($"--url inválida: '{valor}'.");
}
