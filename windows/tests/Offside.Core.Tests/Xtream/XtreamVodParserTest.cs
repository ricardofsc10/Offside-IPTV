using Offside.Core.Xtream;

namespace Offside.Core.Tests.Xtream;

public sealed class XtreamVodParserTest
{
    [Fact]
    public async Task LeFilmesComVariacoesDeFormato()
    {
        var movies = await ParseMovies(
            """
            [{"num":1,"name":"Filme Um","stream_type":"movie","stream_id":201,"stream_icon":"http://example.test/1.jpg",
              "rating":"7.5","added":"1700000000","category_id":"10","container_extension":"MKV"},
             {"name":"Filme Dois","stream_id":"202","stream_icon":"","rating":null,"added":1700000001,
              "category_id":11,"container_extension":"mp4"},
             {"name":"Filme Três","stream_id":203,"category_id":[]}]
            """);
        Assert.Equal(new[] { 201L, 202L, 203L }, movies.Select(m => m.StreamId));
        Assert.Equal("http://example.test/1.jpg", movies[0].PosterUrl);
        Assert.Equal("mkv", movies[0].ContainerExtension);
        Assert.Equal("7.5", movies[0].Rating);
        Assert.Equal(1700000000L, movies[0].AddedAtEpochSeconds);
        Assert.Null(movies[1].PosterUrl);
        Assert.Null(movies[1].Rating);
        Assert.Equal("11", movies[1].CategoryId);
        Assert.Null(movies[2].CategoryId);
        Assert.Equal("mp4", movies[2].ContainerExtension);
    }

    [Fact]
    public async Task IgnoraFilmesSemIdOuNome()
    {
        var movies = await ParseMovies(
            """[{"name":"Sem id"},{"stream_id":1},{"name":"Id inválido","stream_id":"x"},{"name":"Válido","stream_id":2}]""");
        Assert.Equal(new[] { 2L }, movies.Select(m => m.StreamId));
    }

    [Fact]
    public async Task LeSeriesComAsDuasFormasDaData()
    {
        var series = await ParseSeries(
            """
            [{"name":"Série Um","series_id":301,"cover":"http://example.test/s.jpg","plot":"Resumo",
              "releaseDate":"2020-01-01","rating":"8","last_modified":"1700000000","category_id":"20"},
             {"name":"Série Dois","series_id":"302","cover":"","release_date":"2021-05-05","category_id":21},
             {"name":"Sem id"}]
            """);
        Assert.Equal(new[] { 301L, 302L }, series.Select(s => s.SeriesId));
        Assert.Equal("2020-01-01", series[0].ReleaseDate);
        Assert.Equal(1700000000L, series[0].LastModifiedEpochSeconds);
        Assert.Equal("2021-05-05", series[1].ReleaseDate);
        Assert.Null(series[1].CoverUrl);
    }

    [Fact]
    public void LeEpisodiosAgrupadosPorTemporadaNumObjeto()
    {
        var episodes = XtreamParser.ParseSeriesEpisodes(
            """
            {"seasons":[],"info":{"name":"Série"},
             "episodes":{
               "2":[{"id":"1003","episode_num":1,"title":"T2 E1","container_extension":"mkv","season":2,
                     "info":{"duration_secs":2700,"plot":"Resumo","movie_image":"http://example.test/e.jpg"}}],
               "1":[{"id":"1002","episode_num":"2","title":"T1 E2","container_extension":"mp4",
                     "info":{"duration":"00:44:30"}},
                    {"id":1001,"episode_num":1,"title":"T1 E1","info":[]}]}}
            """);
        Assert.Equal(new[] { 1001L, 1002L, 1003L }, episodes.Select(e => e.Id));
        Assert.Equal(new[] { 1, 1, 2 }, episodes.Select(e => e.Season));
        Assert.Equal(2, episodes[1].Number);
        Assert.Equal(2670, episodes[1].DurationSeconds);
        Assert.Equal(2700, episodes[2].DurationSeconds);
        Assert.Equal("mkv", episodes[2].ContainerExtension);
        Assert.Equal("http://example.test/e.jpg", episodes[2].ImageUrl);
        Assert.Null(episodes[0].DurationSeconds);
        Assert.Equal("mp4", episodes[0].ContainerExtension);
    }

    [Fact]
    public void LeEpisodiosNumaListaDeListas()
    {
        var episodes = XtreamParser.ParseSeriesEpisodes(
            """
            {"episodes":[[{"id":"2001","episode_num":1,"season":1}],
                         [{"id":"2002","episode_num":1,"season":"2"},{"id":"2001","episode_num":1,"season":1}]]}
            """);
        Assert.Equal(new[] { 2001L, 2002L }, episodes.Select(e => e.Id));
        Assert.Equal(new[] { 1, 2 }, episodes.Select(e => e.Season));
    }

    [Fact]
    public void EpisodiosSemNumeroFicamNoFimDaTemporada()
    {
        var episodes = XtreamParser.ParseSeriesEpisodes(
            """{"episodes":{"1":[{"id":"3"},{"id":"2","episode_num":2},{"id":"1","episode_num":1}]}}""");
        Assert.Equal(new[] { 1L, 2L, 3L }, episodes.Select(e => e.Id));
    }

    [Fact]
    public void SerieSemEpisodiosDaListaVazia()
    {
        Assert.Empty(XtreamParser.ParseSeriesEpisodes("""{"episodes":[]}"""));
        Assert.Empty(XtreamParser.ParseSeriesEpisodes("""{"seasons":[]}"""));
    }

    [Fact]
    public void EpisodiosNumaRespostaQueNaoEObjetoSaoInvalidos()
    {
        Assert.Throws<XtreamException.MalformedResponse>(() => XtreamParser.ParseSeriesEpisodes("[]"));
    }

    [Fact]
    public void LeODetalheDeUmFilme()
    {
        var info = XtreamParser.ParseMovieInfo(
            """
            {"info":{"plot":"Resumo","duration":"01:35:10","releasedate":"2019-03-01","genre":"Drama",
                     "movie_image":"http://example.test/m.jpg"},
             "movie_data":{"stream_id":201}}
            """);
        Assert.Equal("Resumo", info.Plot);
        Assert.Equal(5710, info.DurationSeconds);
        Assert.Equal("2019-03-01", info.ReleaseDate);
        Assert.Equal("Drama", info.Genre);
        Assert.Equal("http://example.test/m.jpg", info.CoverUrl);
    }

    [Fact]
    public void DetalheSemDadosVemComInfoEmListaVazia()
    {
        var info = XtreamParser.ParseMovieInfo("""{"info":[],"movie_data":{}}""");
        Assert.Null(info.Plot);
        Assert.Null(info.DurationSeconds);
    }

    [Fact]
    public void DuracaoInvalidaOuAZeroEIgnorada()
    {
        var zero = XtreamParser.ParseMovieInfo("""{"info":{"duration_secs":0,"duration":"00:00:00"}}""");
        Assert.Null(zero.DurationSeconds);
        var invalid = XtreamParser.ParseMovieInfo("""{"info":{"duration":"1h30"}}""");
        Assert.Null(invalid.DurationSeconds);
    }

    private static Task<List<Movie>> ParseMovies(string text) =>
        XtreamStreams.Collect(stream => XtreamParser.Movies(stream), text);

    private static Task<List<Series>> ParseSeries(string text) =>
        XtreamStreams.Collect(stream => XtreamParser.Series(stream), text);
}
