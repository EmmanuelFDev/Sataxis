namespace SATAxis.Application.Configuration;

public interface IConfigurationSecretProtector
{
    bool IsProtected(
        string? value
    );
    string Protect(
        string? plainText
    );
    string Unprotect(
        string? protectedOrPlainText
    );
}
