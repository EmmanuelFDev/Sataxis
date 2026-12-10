using System;
using SAP.Middleware.Connector;

namespace SATAxis.Sap.Bridge;

/// <summary>Una configuración por auxiliar. Retirarla cierra sus destinos y pools antes de responder.</summary>
internal sealed class SapNcoDestinationScope : IDestinationConfiguration, IDisposable
{
    private readonly RfcConfigParameters parameters;
    private readonly string name;
    private bool registered;

    internal SapNcoDestinationScope(RfcConfigParameters parameters)
    {
        this.parameters = parameters;
        name = parameters[RfcConfigParameters.Name];
        try
        {
            RfcDestinationManager.RegisterDestinationConfiguration(this);
            registered = true;
        }
        catch { parameters.Clear(); throw; }
    }

    internal RfcDestination Destination => RfcDestinationManager.GetDestination(name);

    public RfcConfigParameters GetParameters(string destinationName) => destinationName == name
        ? new RfcConfigParameters(parameters) : null!;

    public bool ChangeEventsSupported() => false;
    public event RfcDestinationManager.ConfigurationChangeHandler ConfigurationChanged
    {
        add { }
        remove { }
    }

    public void Dispose()
    {
        try
        {
            if (registered)
            {
                // No sustituye EndContext: cada contexto se termina antes de retirar la configuración.
                RfcDestinationManager.UnregisterDestinationConfiguration(this);
                registered = false;
            }
        }
        finally { parameters.Clear(); }
    }
}
