using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;

namespace Tabormat.Api.ModelBinding;

/// <summary>
/// DateTime z query/route/formuláře převádí na UTC. Klient posílá datumy bez offsetu (ToString("s")) a z takového
/// řetězce vznikne Kind=Unspecified, který Npgsql nedovolí porovnat se sloupcem timestamptz (500). Datum bez offsetu
/// se bere jako UTC (stejně jako ukládané hodnoty — viz TabormatDbContext.NormalizeDateTimesToUtc), datum s offsetem
/// se na UTC přepočítá. JSON těla požadavků se tím nemění (ta jdou přes input formattery).
/// </summary>
public sealed class UtcDateTimeModelBinder : IModelBinder
{
    private readonly IModelBinder _inner;

    public UtcDateTimeModelBinder(IModelBinder inner)
    {
        _inner = inner;
    }

    public async Task BindModelAsync(ModelBindingContext bindingContext)
    {
        await _inner.BindModelAsync(bindingContext);

        if (bindingContext.Result.IsModelSet && bindingContext.Result.Model is DateTime value)
        {
            bindingContext.Result = ModelBindingResult.Success(ToUtc(value));
        }
    }

    public static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}

public sealed class UtcDateTimeModelBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        if (context.Metadata.UnderlyingOrModelType != typeof(DateTime))
        {
            return null;
        }

        var loggerFactory = context.Services.GetRequiredService<ILoggerFactory>();
        return new UtcDateTimeModelBinder(new SimpleTypeModelBinder(context.Metadata.ModelType, loggerFactory));
    }
}
