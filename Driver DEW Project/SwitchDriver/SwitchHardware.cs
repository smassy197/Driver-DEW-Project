// TODO fill in this information for your driver, then remove this line!
//
// ASCOM Switch hardware class for ScarzellaDew Manager
//
// Description:	 <To be completed by driver developer>
//
// Implements:	ASCOM Switch interface version: <To be completed by driver developer>
// Author:		(XXX) Your N. Here <your@email.here>

// TODO: Customise the SetConnected and InitialiseHardware methods as needed for your hardware

using ASCOM;
using ASCOM.Astrometry;
using ASCOM.Astrometry.AstroUtils;
using ASCOM.Astrometry.NOVAS;
using ASCOM.DeviceInterface;
using ASCOM.Utilities;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using MQTTnet;
using MQTTnet.Client;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ASCOM.ScarzellaDew_Manager.Switch
{
    //
    // TODO Customise the InitialiseHardware() method with code to set up a communication path to your hardware and validate that the hardware exists
    //
    // TODO Customise the SetConnected() method with code to connect to and disconnect from your hardware
    // NOTE You should not need to customise the code in the Connecting, Connect() and Disconnect() members as these are already fully implemented and call SetConnected() when appropriate.
    //
    // TODO Replace the not implemented exceptions with code to implement the functions or throw the appropriate ASCOM exceptions.
    //

    /// <summary>
    /// ASCOM Switch hardware class for ScarzellaDew Manager.
    /// </summary>
    [HardwareClass()] // Class attribute flag this as a device hardware class that needs to be disposed by the local server when it exits.
    internal static class SwitchHardware
{
    // Constants used for Profile persistence
    internal const string comPortProfileName = "COM Port";
    internal const string comPortDefault = "COM1";
    internal const string traceStateProfileName = "Trace Level";
    internal const string traceStateDefault = "true";

    internal static string DriverProgId = ""; // ASCOM DeviceID (COM ProgID) for this driver, the value is set by the driver's class initialiser.
    private static string DriverDescription = ""; // The value is set by the driver's class initialiser.
    internal static string comPort; // COM port name (if required)
    private static bool connectedState; // Local server's connected state
    private static bool runOnce = false; // Flag to enable "one-off" activities only to run once.
    internal static Util utilities; // ASCOM Utilities object for use as required
    internal static AstroUtils astroUtilities; // ASCOM AstroUtilities object for use as required
    internal static TraceLogger tl; // Local server's trace logger object for diagnostic log with information that you specify

    private static List<Guid> uniqueIds = new List<Guid>(); // List of driver instance unique IDs
    // MQTTnet receiver client to subscribe to incoming device status
    internal static IMqttClient mqttNetClient = null;
    internal static System.Threading.Timer deviceTimeoutTimer = null;
    internal static DateTime lastMessageTime = DateTime.MinValue;
    internal const int DeviceTimeoutMs = 30000; // 30 seconds
    internal static readonly string driverClientId = "driver-" + System.Guid.NewGuid().ToString();
    // Persisted MQTT settings
    internal static string mqttBroker;
    internal const string mqttBrokerDefault = "192.168.1.100";
    internal static int mqttPort;
    internal const int mqttPortDefault = 1883;
    internal static string mqttTopic;
    internal const string mqttTopicDefault = "home/device/switch";
    internal static string mqttUser;
    internal static string mqttPassword;

    /// <summary>
    /// Initializes a new instance of the device Hardware class.
    /// </summary>
    static SwitchHardware()
    {
        try
        {
            // Create the hardware trace logger in the static initialiser.
            // All other initialisation should go in the InitialiseHardware method.
            tl = new TraceLogger("", "ScarzellaDew Manager.Hardware");

            // DriverProgId has to be set here because it used by ReadProfile to get the TraceState flag.
            // Try to get the ProgID from the driver; if it's not yet set (driver constructor hasn't run) use a safe default
            try
            {
                DriverProgId = Switch.DriverProgId;
            }
            catch { DriverProgId = null; }

            // ReadProfile has to go here before anything is written to the log because it loads the TraceLogger enable / disable state.
            try
            {
                ReadProfile(); // Read device configuration from the ASCOM Profile store, including the trace state
            }
            catch (Exception ex)
            {
                // If profile read fails, log and continue with defaults
                try { tl.LogMessageCrLf("SwitchHardware", $"ReadProfile failed: {ex}"); } catch { }
            }

            LogMessage("SwitchHardware", $"Static initialiser completed.");
        }
        catch (Exception ex)
        {
            try { LogMessage("SwitchHardware", $"Initialisation exception: {ex}"); } catch { }
            MessageBox.Show($"SwitchHardware - {ex.Message}\r\n{ex}", $"Exception creating {Switch.DriverProgId}", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // Second device handlers moved into MqttSwitchForm class.

    // MQTT receiver moved into the form class (instance) to allow UI updates. Static hardware class keeps only driverClientId.



    /// <summary>
    /// Place device initialisation code here
    /// </summary>
    /// <remarks>Called every time a new instance of the driver is created.</remarks>
    internal static void InitialiseHardware()
    {
        // This method will be called every time a new ASCOM client loads your driver
        LogMessage("InitialiseHardware", $"Start.");

        // Add any code that you want to run every time a client connects to your driver here

        // Add any code that you only want to run when the first client connects in the if (runOnce == false) block below
        if (runOnce == false)
        {
            LogMessage("InitialiseHardware", $"Starting one-off initialisation.");

            DriverDescription = Switch.DriverDescription; // Get this device's Chooser description

            LogMessage("InitialiseHardware", $"ProgID: {DriverProgId}, Description: {DriverDescription}");

            connectedState = false; // Initialise connected to false
            utilities = new Util(); //Initialise ASCOM Utilities object
            astroUtilities = new AstroUtils(); // Initialise ASCOM Astronomy Utilities object

            LogMessage("InitialiseHardware", "Completed basic initialisation");

            // Add your own "one off" device initialisation here e.g. validating existence of hardware and setting up communications
            // If you are using a serial COM port you will find the COM port name selected by the user through the setup dialogue in the comPort variable.

            LogMessage("InitialiseHardware", $"One-off initialisation complete.");
            runOnce = true; // Set the flag to ensure that this code is not run again
        }
    }

    // PUBLIC COM INTERFACE ISwitchV3 IMPLEMENTATION

    #region Common properties and methods.

    /// <summary>
    /// Displays the Setup Dialogue form.
    /// If the user clicks the OK button to dismiss the form, then
    /// the new settings are saved, otherwise the old values are reloaded.
    /// THIS IS THE ONLY PLACE WHERE SHOWING USER INTERFACE IS ALLOWED!
    /// </summary>
    public static void SetupDialog()
    {
        // Don't permit the setup dialogue if already connected
        if (IsConnected)
        {
            MessageBox.Show("Already connected, just press OK");
            return; // Exit the method if already connected
        }

        using (SetupDialogForm F = new SetupDialogForm(tl))
        {
            var result = F.ShowDialog();
            if (result == DialogResult.OK)
            {
                WriteProfile(); // Persist device configuration values to the ASCOM Profile store
            }
        }
    }

    /// <summary>Returns the list of custom action names supported by this driver.</summary>
    /// <value>An ArrayList of strings (SafeArray collection) containing the names of supported actions.</value>
    public static ArrayList SupportedActions
    {
        get
        {
            LogMessage("SupportedActions Get", "Returning empty ArrayList");
            return new ArrayList();
        }
    }

    /// <summary>Invokes the specified device-specific custom action.</summary>
    /// <param name="ActionName">A well known name agreed by interested parties that represents the action to be carried out.</param>
    /// <param name="ActionParameters">List of required parameters or an <see cref="String.Empty">Empty String</see> if none are required.</param>
    /// <returns>A string response. The meaning of returned strings is set by the driver author.
    /// <para>Suppose filter wheels start to appear with automatic wheel changers; new actions could be <c>QueryWheels</c> and <c>SelectWheel</c>. The former returning a formatted list
    /// of wheel names and the second taking a wheel name and making the change, returning appropriate values to indicate success or failure.</para>
    /// </returns>
    public static string Action(string actionName, string actionParameters)
    {
        LogMessage("Action", $"Action {actionName}, parameters {actionParameters} is not implemented");
        throw new ActionNotImplementedException("Action " + actionName + " is not implemented by this driver");
    }

    /// <summary>
    /// Transmits an arbitrary string to the device and does not wait for a response.
    /// Optionally, protocol framing characters may be added to the string before transmission.
    /// </summary>
    /// <param name="Command">The literal command string to be transmitted.</param>
    /// <param name="Raw">
    /// if set to <c>true</c> the string is transmitted 'as-is'.
    /// If set to <c>false</c> then protocol framing characters may be added prior to transmission.
    /// </param>
    public static void CommandBlind(string command, bool raw)
    {
        CheckConnected("CommandBlind");
        // TODO The optional CommandBlind method should either be implemented OR throw a MethodNotImplementedException
        // If implemented, CommandBlind must send the supplied command to the mount and return immediately without waiting for a response

        throw new MethodNotImplementedException($"CommandBlind - Command:{command}, Raw: {raw}.");
    }

    /// <summary>
    /// Transmits an arbitrary string to the device and waits for a boolean response.
    /// Optionally, protocol framing characters may be added to the string before transmission.
    /// </summary>
    /// <param name="Command">The literal command string to be transmitted.</param>
    /// <param name="Raw">
    /// if set to <c>true</c> the string is transmitted 'as-is'.
    /// If set to <c>false</c> then protocol framing characters may be added prior to transmission.
    /// </param>
    /// <returns>
    /// Returns the interpreted boolean response received from the device.
    /// </returns>
    public static bool CommandBool(string command, bool raw)
    {
        CheckConnected("CommandBool");
        // TODO The optional CommandBool method should either be implemented OR throw a MethodNotImplementedException
        // If implemented, CommandBool must send the supplied command to the mount, wait for a response and parse this to return a True or False value

        throw new MethodNotImplementedException($"CommandBool - Command:{command}, Raw: {raw}.");
    }

    /// <summary>
    /// Transmits an arbitrary string to the device and waits for a string response.
    /// Optionally, protocol framing characters may be added to the string before transmission.
    /// </summary>
    /// <param name="Command">The literal command string to be transmitted.</param>
    /// <param name="Raw">
    /// if set to <c>true</c> the string is transmitted 'as-is'.
    /// If set to <c>false</c> then protocol framing characters may be added prior to transmission.
    /// </param>
    /// <returns>
    /// Returns the string response received from the device.
    /// </returns>
    public static string CommandString(string command, bool raw)
    {
        CheckConnected("CommandString");
        // TODO The optional CommandString method should either be implemented OR throw a MethodNotImplementedException
        // If implemented, CommandString must send the supplied command to the mount and wait for a response before returning this to the client

        throw new MethodNotImplementedException($"CommandString - Command:{command}, Raw: {raw}.");
    }

    /// <summary>
    /// Deterministically release both managed and unmanaged resources that are used by this class.
    /// </summary>
    /// <remarks>
    /// TODO: Release any managed or unmanaged resources that are used in this class.
    /// 
    /// Do not call this method from the Dispose method in your driver class.
    ///
    /// This is because this hardware class is decorated with the <see cref="HardwareClassAttribute"/> attribute and this Dispose() method will be called 
    /// automatically by the  local server executable when it is irretrievably shutting down. This gives you the opportunity to release managed and unmanaged 
    /// resources in a timely fashion and avoid any time delay between local server close down and garbage collection by the .NET runtime.
    ///
    /// For the same reason, do not call the SharedResources.Dispose() method from this method. Any resources used in the static shared resources class
    /// itself should be released in the SharedResources.Dispose() method as usual. The SharedResources.Dispose() method will be called automatically 
    /// by the local server just before it shuts down.
    /// 
    /// </remarks>
    public static void Dispose()
    {
        try { LogMessage("Dispose", $"Disposing of assets and closing down."); } catch { }

        try
        {
            // Clean up the trace logger and utility objects
            tl.Enabled = false;
            tl.Dispose();
            tl = null;
        }
        catch { }

        try
        {
            utilities.Dispose();
            utilities = null;
        }
        catch { }

        try
        {
            astroUtilities.Dispose();
            astroUtilities = null;
        }
        catch { }
    }

    /// <summary>
    /// Synchronously connects to or disconnects from the hardware
    /// </summary>
    /// <param name="uniqueId">Driver's unique ID</param>
    /// <param name="newState">New state: Connected or Disconnected</param>
    public static void SetConnected(Guid uniqueId, bool newState)
    {
        // Check whether we are connecting or disconnecting
        if (newState) // We are connecting
        {
            // Check whether this driver instance has already connected
            if (uniqueIds.Contains(uniqueId)) // Instance already connected
            {
                // Ignore the request, the unique ID is already in the list
                LogMessage("SetConnected", $"Ignoring request to connect because the device is already connected.");
            }
            else // Instance not already connected, so connect it
            {
                // Check whether this is the first connection to the hardware
                if (uniqueIds.Count == 0) // This is the first connection to the hardware so initiate the hardware connection
                {
                    //
                    // Add hardware connect logic here
                    //
                    LogMessage("SetConnected", $"Connecting to hardware.");
                }
                else // Other device instances are connected so the hardware is already connected
                {
                    // Since the hardware is already connected no action is required
                    LogMessage("SetConnected", $"Hardware already connected.");
                }

                // The hardware either "already was" or "is now" connected, so add the driver unique ID to the connected list
                uniqueIds.Add(uniqueId);
                LogMessage("SetConnected", $"Unique id {uniqueId} added to the connection list.");
            }
        }
        else // We are disconnecting
        {
            // Check whether this driver instance has already disconnected
            if (!uniqueIds.Contains(uniqueId)) // Instance not connected so ignore request
            {
                // Ignore the request, the unique ID is not in the list
                LogMessage("SetConnected", $"Ignoring request to disconnect because the device is already disconnected.");
            }
            else // Instance currently connected so disconnect it
            {
                // Remove the driver unique ID to the connected list
                uniqueIds.Remove(uniqueId);
                LogMessage("SetConnected", $"Unique id {uniqueId} removed from the connection list.");

                // Check whether there are now any connected driver instances 
                if (uniqueIds.Count == 0) // There are no connected driver instances so disconnect from the hardware
                {
                    //
                    // Add hardware disconnect logic here
                    //
                }
                else // Other device instances are connected so do not disconnect the hardware
                {
                    // No action is required
                    LogMessage("SetConnected", $"Hardware already connected.");
                }
            }
        }

        // Log the current connected state
        LogMessage("SetConnected", $"Currently connected driver ids:");
        foreach (Guid id in uniqueIds)
        {
            LogMessage("SetConnected", $" ID {id} is connected");
        }
    }

    /// <summary>
    /// Returns a description of the device, such as manufacturer and model number. Any ASCII characters may be used.
    /// </summary>
    /// <value>The description.</value>
    public static string Description
    {
        // TODO customise this device description if required
        get
        {
            LogMessage("Description Get", DriverDescription);
            return DriverDescription;
        }
    }

    /// <summary>
    /// Descriptive and version information about this ASCOM driver.
    /// </summary>
    public static string DriverInfo
    {
        get
        {
            Version version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            // TODO customise this driver description if required
            string driverInfo = $"Information about the driver itself. Version: {version.Major}.{version.Minor}";
            LogMessage("DriverInfo Get", driverInfo);
            return driverInfo;
        }
    }

    /// <summary>
    /// A string containing only the major and minor version of the driver formatted as 'm.n'.
    /// </summary>
    public static string DriverVersion
    {
        get
        {
            Version version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            string driverVersion = $"{version.Major}.{version.Minor}";
            LogMessage("DriverVersion Get", driverVersion);
            return driverVersion;
        }
    }

    /// <summary>
    /// The interface version number that this device supports.
    /// </summary>
    public static short InterfaceVersion
    {
        // set by the driver wizard
        get
        {
            LogMessage("InterfaceVersion Get", "3");
            return Convert.ToInt16("3");
        }
    }

    /// <summary>
    /// The short name of the driver, for display purposes
    /// </summary>
    public static string Name
    {
        // TODO customise this device name as required
        get
        {
            string name = "Short driver name - please customise";
            LogMessage("Name Get", name);
            return name;
        }
    }

    #endregion

    #region ISwitch Implementation

    private static short numSwitch = 0;

    /// <summary>
    /// The number of switches managed by this driver
    /// </summary>
    /// <returns>The number of devices managed by this driver.</returns>
    internal static short MaxSwitch
    {
        get
        {
            LogMessage("MaxSwitch Get", numSwitch.ToString());
            return numSwitch;
        }
    }

    /// <summary>
    /// Return the name of switch device n.
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <returns>The name of the device</returns>
    internal static string GetSwitchName(short id)
    {
        Validate("GetSwitchName", id);
        LogMessage("GetSwitchName", $"GetSwitchName({id}) - not implemented");
        throw new MethodNotImplementedException("GetSwitchName");
    }

    /// <summary>
    /// Set a switch device name to a specified value.
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <param name="name">The name of the device</param>
    internal static void SetSwitchName(short id, string name)
    {
        Validate("SetSwitchName", id);
        LogMessage("SetSwitchName", $"SetSwitchName({id}) = {name} - not implemented");
        throw new MethodNotImplementedException("SetSwitchName");
    }

    /// <summary>
    /// Gets the description of the specified switch device. This is to allow a fuller description of
    /// the device to be returned, for example for a tool tip.
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <returns>
    /// String giving the device description.
    /// </returns>
    internal static string GetSwitchDescription(short id)
    {
        Validate("GetSwitchDescription", id);
        LogMessage("GetSwitchDescription", $"GetSwitchDescription({id}) - not implemented");
        throw new MethodNotImplementedException("GetSwitchDescription");
    }

    /// <summary>
    /// Reports if the specified switch device can be written to, default true.
    /// This is false if the device cannot be written to, for example a limit switch or a sensor.
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <returns>
    /// <c>true</c> if the device can be written to, otherwise <c>false</c>.
    /// </returns>
    internal static bool CanWrite(short id)
    {
        bool writable = true;
        Validate("CanWrite", id);
        // default behavour is to report true
        LogMessage("CanWrite", $"CanWrite({id}): {writable}");
        return true;
    }

    #region Boolean switch members

    /// <summary>
    /// Return the state of switch device id as a boolean
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <returns>True or false</returns>
    internal static bool GetSwitch(short id)
    {
        Validate("GetSwitch", id);
        LogMessage("GetSwitch", $"GetSwitch({id}) - not implemented");
        throw new MethodNotImplementedException("GetSwitch");
    }

    /// <summary>
    /// Sets a switch controller device to the specified state, true or false.
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <param name="state">The required control state</param>
    internal static void SetSwitch(short id, bool state)
    {
        Validate("SetSwitch", id);
        if (!CanWrite(id))
        {
            var str = $"SetSwitch({id}) - Cannot Write";
            LogMessage("SetSwitch", str);
            throw new MethodNotImplementedException(str);
        }
        LogMessage("SetSwitch", $"SetSwitch({id}) = {state} - not implemented");
        throw new MethodNotImplementedException("SetSwitch");
    }

    #endregion

    #region Analogue members

    /// <summary>
    /// Returns the maximum value for this switch device, this must be greater than <see cref="MinSwitchValue"/>.
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <returns>The maximum value to which this device can be set or which a read only sensor will return.</returns>
    internal static double MaxSwitchValue(short id)
    {
        Validate("MaxSwitchValue", id);
        LogMessage("MaxSwitchValue", $"MaxSwitchValue({id}) - not implemented");
        throw new MethodNotImplementedException("MaxSwitchValue");
    }

    /// <summary>
    /// Returns the minimum value for this switch device, this must be less than <see cref="MaxSwitchValue"/>
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <returns>The minimum value to which this device can be set or which a read only sensor will return.</returns>
    internal static double MinSwitchValue(short id)
    {
        Validate("MinSwitchValue", id);
        LogMessage("MinSwitchValue", $"MinSwitchValue({id}) - not implemented");
        throw new MethodNotImplementedException("MinSwitchValue");
    }

    /// <summary>
    /// Returns the step size that this device supports (the difference between successive values of the device).
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <returns>The step size for this device.</returns>
    internal static double SwitchStep(short id)
    {
        Validate("SwitchStep", id);
        LogMessage("SwitchStep", $"SwitchStep({id}) - not implemented");
        throw new MethodNotImplementedException("SwitchStep");
    }

    /// <summary>
    /// Returns the value for switch device id as a double
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <returns>The value for this switch, this is expected to be between <see cref="MinSwitchValue"/> and
    /// <see cref="MaxSwitchValue"/>.</returns>
    internal static double GetSwitchValue(short id)
    {
        Validate("GetSwitchValue", id);
        LogMessage("GetSwitchValue", $"GetSwitchValue({id}) - not implemented");
        throw new MethodNotImplementedException("GetSwitchValue");
    }

    /// <summary>
    /// Set the value for this device as a double.
    /// </summary>
    /// <param name="id">The device number (0 to <see cref="MaxSwitch"/> - 1)</param>
    /// <param name="value">The value to be set, between <see cref="MinSwitchValue"/> and <see cref="MaxSwitchValue"/></param>
    internal static void SetSwitchValue(short id, double value)
    {
        Validate("SetSwitchValue", id, value);
        if (!CanWrite(id))
        {
            LogMessage("SetSwitchValue", $"SetSwitchValue({id}) - Cannot write");
            throw new ASCOM.MethodNotImplementedException($"SetSwitchValue({id}) - Cannot write");
        }
        LogMessage("SetSwitchValue", $"SetSwitchValue({id}) = {value} - not implemented");
        throw new MethodNotImplementedException("SetSwitchValue");
    }

    #endregion

    #region Async members

    /// <summary>
    /// Set a boolean switch's state asynchronously
    /// </summary>
    /// <exception cref="MethodNotImplementedException">When CanAsync(id) is false.</exception>
    /// <param name="id">Switch number.</param>
    /// <param name="state">New boolean state.</param>
    /// <remarks>
    /// <p style="color:red"><b>This is an optional method and can throw a <see cref="MethodNotImplementedException"/> when <see cref="CanAsync(short)"/> is <see langword="false"/>.</b></p>
    /// </remarks>
    public static void SetAsync(short id, bool state)
    {
        Validate("SetAsync", id);
        if (!CanAsync(id))
        {
            var message = $"SetAsync({id}) - Switch cannot operate asynchronously";
            LogMessage("SetAsync", message);
            throw new MethodNotImplementedException(message);
        }

        // Implement async support here if required
        LogMessage("SetAsync", $"SetAsync({id}) = {state} - not implemented");
        throw new MethodNotImplementedException("SetAsync");
    }

    /// <summary>
    /// Set a switch's value asynchronously
    /// </summary>
    /// <param name="id">Switch number.</param>
    /// <param name="value">New double value.</param>
    /// <p style="color:red"><b>This is an optional method and can throw a <see cref="MethodNotImplementedException"/> when <see cref="CanAsync(short)"/> is <see langword="false"/>.</b></p>
    /// <exception cref="MethodNotImplementedException">When CanAsync(id) is false.</exception>
    /// <remarks>
    /// <p style="color:red"><b>This is an optional method and can throw a <see cref="MethodNotImplementedException"/> when <see cref="CanAsync(short)"/> is <see langword="false"/>.</b></p>
    /// </remarks>
    public static void SetAsyncValue(short id, double value)
    {
        Validate("SetSwitchValue", id, value);
        if (!CanWrite(id))
        {
            LogMessage("SetSwitchValue", $"SetSwitchValue({id}) - Cannot write");
            throw new ASCOM.MethodNotImplementedException($"SetSwitchValue({id}) - Cannot write");
        }

        // Implement async support here if required
        LogMessage("SetSwitchValue", $"SetSwitchValue({id}) = {value} - not implemented");
        throw new MethodNotImplementedException("SetSwitchValue");
    }

    /// <summary>
    /// Flag indicating whether this switch can operate asynchronously.
    /// </summary>
    /// <param name="id">Switch number.</param>
    /// <returns>True if the switch can operate asynchronously.</returns>
    /// <exception cref="MethodNotImplementedException">When CanAsync(id) is false.</exception>
    /// <remarks>
    /// <p style="color:red"><b>This is a mandatory method and must not throw a <see cref="MethodNotImplementedException"/>.</b></p>
    /// </remarks>
    public static bool CanAsync(short id)
    {
        const bool ASYNC_SUPPORT_DEFAULT = false;

        Validate("CanAsync", id);

        // Default behaviour is not to support async operation
        LogMessage("CanAsync", $"CanAsync({id}): {ASYNC_SUPPORT_DEFAULT}");
        return ASYNC_SUPPORT_DEFAULT;
    }

    /// <summary>
    /// Completion variable for asynchronous switch state change operations.
    /// </summary>
    /// <param name="id">Switch number.</param>
    /// <exception cref="OperationCancelledException">When an in-progress operation is cancelled by the <see cref="CancelAsync(short)"/> method.</exception>
    /// <returns>False while an asynchronous operation is underway and true when it has completed.</returns>
    /// <remarks>
    /// <p style="color:red"><b>This is a mandatory method and must not throw a <see cref="MethodNotImplementedException"/>.</b></p>
    /// </remarks>
    public static bool StateChangeComplete(short id)
    {
        const bool STATE_CHANGE_COMPLETE_DEFAULT = true;

        Validate("StateChangeComplete", id);
        LogMessage("StateChangeComplete", $"StateChangeComplete({id}) - Returning {STATE_CHANGE_COMPLETE_DEFAULT}");
        return STATE_CHANGE_COMPLETE_DEFAULT;
    }

    /// <summary>
    /// Cancels an in-progress asynchronous state change operation.
    /// </summary>
    /// <param name="id">Switch number.</param>
    /// <exception cref="MethodNotImplementedException">When it is not possible to cancel an asynchronous change.</exception>
    /// <remarks>
    /// <p style="color:red"><b>This is an optional method and can throw a <see cref="MethodNotImplementedException"/>.</b></p>
    /// This method must be implemented if it is possible for the device to cancel an asynchronous state change operation, otherwise it must throw a <see cref="MethodNotImplementedException"/>.
    /// </remarks>
    public static void CancelAsync(short id)
    {
        Validate("CancelAsync", id);
        LogMessage("CancelAsync", $"CancelAsync({id}) - not implemented");
        throw new MethodNotImplementedException("CancelAsync");
    }

    #endregion

    #endregion

    #region Private methods

    /// <summary>
    /// Checks that the switch id is in range and throws an InvalidValueException if it isn't
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="id">The id.</param>
    private static void Validate(string message, short id)
    {
        if (id < 0 || id >= numSwitch)
        {
            LogMessage(message, string.Format("Switch {0} not available, range is 0 to {1}", id, numSwitch - 1));
            throw new InvalidValueException(message, id.ToString(), string.Format("0 to {0}", numSwitch - 1));
        }
    }

    /// <summary>
    /// Checks that the switch id and value are in range and throws an
    /// InvalidValueException if they are not.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="id">The id.</param>
    /// <param name="value">The value.</param>
    private static void Validate(string message, short id, double value)
    {
        Validate(message, id);
        var min = MinSwitchValue(id);
        var max = MaxSwitchValue(id);
        if (value < min || value > max)
        {
            LogMessage(message, string.Format("Value {1} for Switch {0} is out of the allowed range {2} to {3}", id, value, min, max));
            throw new InvalidValueException(message, value.ToString(), string.Format("Switch({0}) range {1} to {2}", id, min, max));
        }
    }

    #endregion

    #region Private properties and methods
    // Useful methods that can be used as required to help with driver development

    /// <summary>
    /// Returns true if there is a valid connection to the driver hardware
    /// </summary>
    private static bool IsConnected
    {
        get
        {
            // TODO check that the driver hardware connection exists and is connected to the hardware
            return connectedState;
        }
    }

    /// <summary>
    /// Use this function to throw an exception if we aren't connected to the hardware
    /// </summary>
    /// <param name="message"></param>
    private static void CheckConnected(string message)
    {
        if (!IsConnected)
        {
            throw new NotConnectedException(message);
        }
    }

    /// <summary>
    /// Read the device configuration from the ASCOM Profile store
    /// </summary>
    internal static void ReadProfile()
    {
        using (Profile driverProfile = new Profile())
        {
            driverProfile.DeviceType = "Switch";
            tl.Enabled = Convert.ToBoolean(driverProfile.GetValue(DriverProgId, traceStateProfileName, string.Empty, traceStateDefault));
            comPort = driverProfile.GetValue(DriverProgId, comPortProfileName, string.Empty, comPortDefault);
            try { mqttBroker = driverProfile.GetValue(DriverProgId, "MqttBroker", string.Empty, mqttBrokerDefault); } catch { mqttBroker = mqttBrokerDefault; }
            try { mqttPort = int.TryParse(driverProfile.GetValue(DriverProgId, "MqttPort", string.Empty, mqttPortDefault.ToString()), out var mp) ? mp : mqttPortDefault; } catch { mqttPort = mqttPortDefault; }
            try { mqttTopic = driverProfile.GetValue(DriverProgId, "MqttTopic", string.Empty, mqttTopicDefault); } catch { mqttTopic = mqttTopicDefault; }
            try { mqttUser = driverProfile.GetValue(DriverProgId, "MqttUser", string.Empty, string.Empty); if (string.IsNullOrEmpty(mqttUser)) mqttUser = null; } catch { mqttUser = null; }
            try { mqttPassword = driverProfile.GetValue(DriverProgId, "MqttPassword", string.Empty, string.Empty); if (string.IsNullOrEmpty(mqttPassword)) mqttPassword = null; } catch { mqttPassword = null; }
        }
    }

    /// <summary>
    /// Write the device configuration to the  ASCOM  Profile store
    /// </summary>
    internal static void WriteProfile()
    {
        using (Profile driverProfile = new Profile())
        {
            driverProfile.DeviceType = "Switch";
            driverProfile.WriteValue(DriverProgId, traceStateProfileName, tl.Enabled.ToString());
            driverProfile.WriteValue(DriverProgId, comPortProfileName, comPort.ToString());
            try { driverProfile.WriteValue(DriverProgId, "MqttBroker", mqttBroker ?? mqttBrokerDefault); } catch { }
            try { driverProfile.WriteValue(DriverProgId, "MqttPort", (mqttPort != 0 ? mqttPort : mqttPortDefault).ToString()); } catch { }
            try { driverProfile.WriteValue(DriverProgId, "MqttTopic", mqttTopic ?? mqttTopicDefault); } catch { }
            try { driverProfile.WriteValue(DriverProgId, "MqttUser", mqttUser ?? string.Empty); } catch { }
            try { driverProfile.WriteValue(DriverProgId, "MqttPassword", mqttPassword ?? string.Empty); } catch { }
        }
    }

    /// <summary>
    /// Log helper function that takes identifier and message strings
    /// </summary>
    /// <param name="identifier"></param>
    /// <param name="message"></param>
    internal static void LogMessage(string identifier, string message)
    {
        tl.LogMessageCrLf(identifier, message);
    }

    /// <summary>
    /// Log helper function that takes formatted strings and arguments
    /// </summary>
    /// <param name="identifier"></param>
    /// <param name="message"></param>
    /// <param name="args"></param>
    internal static void LogMessage(string identifier, string message, params object[] args)
    {
        var msg = string.Format(message, args);
        LogMessage(identifier, msg);
    }
    #endregion
}
// Simple MQTT client and a small WinForms UI to send ON/OFF messages
// Implemented here to avoid adding external NuGet packages.
internal class SimpleMqttClient : IDisposable
{
    private readonly string host;
    private readonly int port;
    private System.Net.Sockets.TcpClient tcp;
    private System.Net.Sockets.NetworkStream stream;
    private bool connected = false;
    private Thread readThread;
    private readonly object writeLock = new object();
    private ushort nextPacketId = 1;

    // Called when a PUBLISH is received: topic, payload
    public Action<string, string> OnMessageReceived;

    public SimpleMqttClient(string host, int port = 1883)
    {
        this.host = host;
        this.port = port;
    }

    public void Connect(string clientId = null, int keepAliveSeconds = 60, string username = null, string password = null, Action<string> progress = null)
    {
        if (connected) return;
        tcp = new System.Net.Sockets.TcpClient();
        progress?.Invoke("TCP: connecting");
        tcp.Connect(host, port);
        progress?.Invoke("TCP: connected");
        stream = tcp.GetStream();

        if (string.IsNullOrEmpty(clientId)) clientId = Guid.NewGuid().ToString();
        var payload = new System.Collections.Generic.List<byte>();
        // Client Identifier
        payload.AddRange(EncodeString(clientId));

        // Will Flag etc not used

        // Username/Password flags
        bool hasUsername = !string.IsNullOrEmpty(username);
        bool hasPassword = !string.IsNullOrEmpty(password);

        var vh = new System.Collections.Generic.List<byte>();
        // Protocol Name
        vh.Add(0x00); vh.Add(0x04);
        vh.Add((byte)'M'); vh.Add((byte)'Q'); vh.Add((byte)'T'); vh.Add((byte)'T');
        // Protocol Level
        vh.Add(0x04);
        // Connect Flags: bit 1 CleanSession set; username/password bits set as needed
        byte connectFlags = 0x02; // Clean Session
        if (hasUsername) connectFlags |= 0x80;
        if (hasPassword) connectFlags |= 0x40;
        vh.Add(connectFlags);
        // KeepAlive
        vh.Add((byte)(keepAliveSeconds >> 8));
        vh.Add((byte)(keepAliveSeconds & 0xFF));

        // Append username/password to payload if present
        if (hasUsername)
        {
            payload.AddRange(EncodeString(username));
        }
        if (hasPassword)
        {
            payload.AddRange(EncodeString(password));
        }

        int remaining = vh.Count + payload.Count;
        var header = new byte[] { 0x10 };
        var remainingBytes = EncodeRemainingLength(remaining);

        progress?.Invoke("Sending CONNECT packet");
        stream.Write(header, 0, header.Length);
        stream.Write(remainingBytes, 0, remainingBytes.Length);
        stream.Write(vh.ToArray(), 0, vh.Count);
        stream.Write(payload.ToArray(), 0, payload.Count);
        progress?.Invoke("CONNECT sent, waiting CONNACK");

        int fh = stream.ReadByte();
        if (fh != 0x20) throw new Exception("Invalid CONNACK received");
        int rl = ReadRemainingLength(stream);
        byte[] connack = new byte[rl];
        int read = 0;
        while (read < rl)
        {
            int r = stream.Read(connack, read, rl - read);
            if (r <= 0) throw new Exception("Failed to read CONNACK");
            read += r;
        }
        if (connack.Length < 2) throw new Exception("Bad CONNACK");
        byte returnCode = connack[1];
        progress?.Invoke($"CONNACK return code: {returnCode}");
        if (returnCode != 0x00) throw new Exception($"CONNACK return code: {returnCode}");

        connected = true;
        progress?.Invoke("Client connected (connected=true)");

        // start read loop
        readThread = new Thread(ReadLoop) { IsBackground = true };
        readThread.Start();
    }

    public void Publish(string topic, string payload)
    {
        if (!connected) throw new InvalidOperationException("Not connected");
        var topicBytes = EncodeString(topic);
        var payloadBytes = System.Text.Encoding.UTF8.GetBytes(payload ?? "");
        int remaining = topicBytes.Length + payloadBytes.Length;
        byte fixedHeader = 0x30; // PUBLISH, QoS0

        var remainingBytes = EncodeRemainingLength(remaining);
        lock (writeLock)
        {
            stream.Write(new byte[] { fixedHeader }, 0, 1);
            stream.Write(remainingBytes, 0, remainingBytes.Length);
            stream.Write(topicBytes, 0, topicBytes.Length);
            if (payloadBytes.Length > 0)
                stream.Write(payloadBytes, 0, payloadBytes.Length);
        }
    }

    public void Subscribe(string topic)
    {
        if (!connected) throw new InvalidOperationException("Not connected");
        var topicBytes = EncodeString(topic);
        // Packet Identifier
        var pid = nextPacketId++;
        if (nextPacketId == 0) nextPacketId = 1;

        int remaining = 2 + topicBytes.Length + 1; // PacketId (2) + topic + QoS
        byte fixedHeader = 0x82; // SUBSCRIBE with QoS1
        var remainingBytes = EncodeRemainingLength(remaining);
        lock (writeLock)
        {
            stream.Write(new byte[] { fixedHeader }, 0, 1);
            stream.Write(remainingBytes, 0, remainingBytes.Length);
            // Packet Identifier
            stream.Write(new byte[] { (byte)(pid >> 8), (byte)(pid & 0xFF) }, 0, 2);
            // Topic filter
            stream.Write(topicBytes, 0, topicBytes.Length);
            // Requested QoS 0
            stream.WriteByte(0x00);
        }
    }

    public void Disconnect()
    {
        if (!connected) return;
        try { stream.Write(new byte[] { 0xE0, 0x00 }, 0, 2); } catch { }
        try { connected = false; } catch { }
        try { readThread?.Join(500); } catch { }
        try { stream.Close(); } catch { }
        try { tcp.Close(); } catch { }
        connected = false;
    }

    private static byte[] EncodeString(string s)
    {
        var bs = System.Text.Encoding.UTF8.GetBytes(s);
        byte msb = (byte)(bs.Length >> 8);
        byte lsb = (byte)(bs.Length & 0xFF);
        var outb = new byte[2 + bs.Length];
        outb[0] = msb; outb[1] = lsb;
        Buffer.BlockCopy(bs, 0, outb, 2, bs.Length);
        return outb;
    }

    private void ReadLoop()
    {
        try
        {
            while (connected)
            {
                int fh = stream.ReadByte();
                if (fh == -1) break;
                byte first = (byte)fh;
                int rl = ReadRemainingLength(stream);
                var buffer = new byte[rl];
                int read = 0;
                while (read < rl)
                {
                    int r = stream.Read(buffer, read, rl - read);
                    if (r <= 0) throw new Exception("Stream closed while reading packet");
                    read += r;
                }

                byte packetType = (byte)(first & 0xF0);
                if (packetType == 0x30) // PUBLISH QoS0
                {
                    int pos = 0;
                    int topicLen = (buffer[pos++] << 8) | buffer[pos++];
                    string topic = System.Text.Encoding.UTF8.GetString(buffer, pos, topicLen);
                    pos += topicLen;
                    int payloadLen = rl - (2 + topicLen);
                    string payload = string.Empty;
                    if (payloadLen > 0)
                    {
                        payload = System.Text.Encoding.UTF8.GetString(buffer, pos, payloadLen);
                    }
                    try
                    {
                        OnMessageReceived?.Invoke(topic, payload);
                    }
                    catch { }
                }
                else
                {
                    // ignore other packet types for now
                }
            }
        }
        catch { }
        finally
        {
            try { connected = false; } catch { }
        }
    }

    private static byte[] EncodeRemainingLength(int length)
    {
        var buffer = new System.Collections.Generic.List<byte>();
        int x = length;
        do
        {
            byte digit = (byte)(x % 128);
            x = x / 128;
            if (x > 0) digit = (byte)(digit | 0x80);
            buffer.Add(digit);
        } while (x > 0);
        return buffer.ToArray();
    }

    private static int ReadRemainingLength(System.Net.Sockets.NetworkStream s)
    {
        int multiplier = 1;
        int value = 0;
        int digit;
        do
        {
            digit = s.ReadByte();
            if (digit == -1) throw new Exception("Stream closed while reading remaining length");
            value += (digit & 127) * multiplier;
            multiplier *= 128;
            if (multiplier > 128 * 128 * 128) throw new Exception("Malformed Remaining Length");
        } while ((digit & 128) != 0);
        return value;
    }

    public void Dispose()
    {
        Disconnect();
    }
}

internal class MqttSwitchForm : System.Windows.Forms.Form
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [System.Runtime.InteropServices.DllImport("crypt32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Auto)]
    private static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [System.Runtime.InteropServices.DllImport("crypt32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Auto)]
    private static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, StringBuilder ppszDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DATA_BLOB pDataOut);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[] DpapiProtect(byte[] data)
    {
        if (data == null || data.Length == 0) return data;
        var inBlob = new DATA_BLOB();
        inBlob.cbData = data.Length;
        inBlob.pbData = Marshal.AllocHGlobal(data.Length);
        Marshal.Copy(data, 0, inBlob.pbData, data.Length);
        try
        {
            if (!CryptProtectData(ref inBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var outBlob))
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
            var protectedBytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, protectedBytes, 0, outBlob.cbData);
            LocalFree(outBlob.pbData);
            return protectedBytes;
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.pbData);
        }
    }

    private static byte[] DpapiUnprotect(byte[] protectedData)
    {
        if (protectedData == null || protectedData.Length == 0) return protectedData;
        var inBlob = new DATA_BLOB();
        inBlob.cbData = protectedData.Length;
        inBlob.pbData = Marshal.AllocHGlobal(protectedData.Length);
        Marshal.Copy(protectedData, 0, inBlob.pbData, protectedData.Length);
        try
        {
            if (!CryptUnprotectData(ref inBlob, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var outBlob))
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
            var bytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, bytes, 0, outBlob.cbData);
            LocalFree(outBlob.pbData);
            return bytes;
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.pbData);
        }
    }

    private System.Windows.Forms.Label lblBroker;
    private System.Windows.Forms.TextBox txtBroker;
    private System.Windows.Forms.Label lblPort;
    private System.Windows.Forms.TextBox txtPort;
    private System.Windows.Forms.Label lblTopic;
    private System.Windows.Forms.TextBox txtTopic;
    private System.Windows.Forms.Label lblUser;
    private System.Windows.Forms.TextBox txtUser;
    private System.Windows.Forms.Label lblPassword;
    private System.Windows.Forms.TextBox txtPassword;
    private System.Windows.Forms.Button btnConnect;
    private System.Windows.Forms.TextBox txtProfileName;
    private System.Windows.Forms.Button btnSaveProfile;
    // cmbProfiles removed per request
    private System.Windows.Forms.Button btnLoadProfile;
    private System.Windows.Forms.Button btnOn;
    private System.Windows.Forms.Button btnOff;
    private System.Windows.Forms.Label lblStatus;
    private SimpleMqttClient mqttClient;
    private IMqttClient mqttNetClient;
    private System.Threading.Timer localDeviceTimer;
    private DateTime localLastSeen = DateTime.MinValue;
    private const int LocalDeviceTimeoutMs = 30000; // 30s
    private System.Windows.Forms.TextBox txtLog;
    private System.Windows.Forms.TrackBar trackDim;
    private System.Windows.Forms.Label lblDim;
    private System.Windows.Forms.Label lblDimValue;
    private System.Windows.Forms.Button btnSetDim;
    private System.Windows.Forms.Label lblDevice1;
    private System.Windows.Forms.Button btnOn2;
    private System.Windows.Forms.Button btnOff2;
    private System.Windows.Forms.TrackBar trackDim2;
    private System.Windows.Forms.Label lblDimValue2;
    private System.Windows.Forms.Button btnSetDim2;
    private System.Windows.Forms.Label lblDevice2;

    public MqttSwitchForm()
    {
        InitializeComponent();
        try { LoadProfileList(); } catch { }
    }

    private void InitializeComponent()
    {
        this.lblBroker = new System.Windows.Forms.Label();
        this.txtBroker = new System.Windows.Forms.TextBox();
        this.lblPort = new System.Windows.Forms.Label();
        this.txtPort = new System.Windows.Forms.TextBox();
        this.lblTopic = new System.Windows.Forms.Label();
        this.txtTopic = new System.Windows.Forms.TextBox();
        this.lblUser = new System.Windows.Forms.Label();
        this.txtUser = new System.Windows.Forms.TextBox();
        this.lblPassword = new System.Windows.Forms.Label();
        this.txtPassword = new System.Windows.Forms.TextBox();
        this.btnConnect = new System.Windows.Forms.Button();
        this.txtProfileName = new System.Windows.Forms.TextBox();
        this.btnSaveProfile = new System.Windows.Forms.Button();
        // cmbProfiles removed
        this.btnLoadProfile = new System.Windows.Forms.Button();
        this.btnOn = new System.Windows.Forms.Button();
        this.btnOff = new System.Windows.Forms.Button();
        this.trackDim = new System.Windows.Forms.TrackBar();
        this.lblDim = new System.Windows.Forms.Label();
        this.lblDimValue = new System.Windows.Forms.Label();
        this.btnSetDim = new System.Windows.Forms.Button();
        this.lblStatus = new System.Windows.Forms.Label();
        this.lblDevice2 = new System.Windows.Forms.Label();
        this.btnOn2 = new System.Windows.Forms.Button();
        this.btnOff2 = new System.Windows.Forms.Button();
        this.trackDim2 = new System.Windows.Forms.TrackBar();
        this.lblDimValue2 = new System.Windows.Forms.Label();
        this.btnSetDim2 = new System.Windows.Forms.Button();
        this.txtLog = new System.Windows.Forms.TextBox();
        this.SuspendLayout();
        // 
        // lblBroker
        // 
        this.lblBroker.AutoSize = true;
        this.lblBroker.Location = new System.Drawing.Point(12, 15);
        this.lblBroker.Name = "lblBroker";
        this.lblBroker.Size = new System.Drawing.Size(64, 13);
        this.lblBroker.TabIndex = 0;
        this.lblBroker.Text = "Broker (IP):";
        // 
        // txtBroker
        // 
        this.txtBroker.Location = new System.Drawing.Point(90, 12);
        this.txtBroker.Name = "txtBroker";
        this.txtBroker.Size = new System.Drawing.Size(150, 20);
        this.txtBroker.TabIndex = 1;
        this.txtBroker.Text = "192.168.1.100";
        // 
        // lblPort
        // 
        this.lblPort.AutoSize = true;
        this.lblPort.Location = new System.Drawing.Point(12, 45);
        this.lblPort.Name = "lblPort";
        this.lblPort.Size = new System.Drawing.Size(29, 13);
        this.lblPort.TabIndex = 2;
        this.lblPort.Text = "Port";
        // 
        // txtPort
        // 
        this.txtPort.Location = new System.Drawing.Point(90, 42);
        this.txtPort.Name = "txtPort";
        this.txtPort.Size = new System.Drawing.Size(60, 20);
        this.txtPort.TabIndex = 3;
        this.txtPort.Text = "1883";
        // 
        // lblTopic
        // 
        this.lblTopic.AutoSize = true;
        this.lblTopic.Location = new System.Drawing.Point(12, 75);
        this.lblTopic.Name = "lblTopic";
        this.lblTopic.Size = new System.Drawing.Size(34, 13);
        this.lblTopic.TabIndex = 4;
        this.lblTopic.Text = "Topic";
        // 
        // txtTopic
        // 
        this.txtTopic.Location = new System.Drawing.Point(90, 72);
        this.txtTopic.Name = "txtTopic";
        this.txtTopic.Size = new System.Drawing.Size(150, 20);
        this.txtTopic.TabIndex = 5;
        this.txtTopic.Text = "home/device/switch";
        // 
        // lblUser
        // 
        this.lblUser.AutoSize = true;
        this.lblUser.Location = new System.Drawing.Point(12, 102);
        this.lblUser.Name = "lblUser";
        this.lblUser.Size = new System.Drawing.Size(58, 13);
        this.lblUser.TabIndex = 10;
        this.lblUser.Text = "Username";
        // 
        // txtUser
        // 
        this.txtUser.Location = new System.Drawing.Point(90, 99);
        this.txtUser.Name = "txtUser";
        this.txtUser.Size = new System.Drawing.Size(150, 20);
        this.txtUser.TabIndex = 11;
        this.txtUser.Text = "";
        // 
        // lblPassword
        // 
        this.lblPassword.AutoSize = true;
        this.lblPassword.Location = new System.Drawing.Point(12, 132);
        this.lblPassword.Name = "lblPassword";
        this.lblPassword.Size = new System.Drawing.Size(53, 13);
        this.lblPassword.TabIndex = 12;
        this.lblPassword.Text = "Password";
        // 
        // txtPassword
        // 
        this.txtPassword.Location = new System.Drawing.Point(90, 129);
        this.txtPassword.Name = "txtPassword";
        this.txtPassword.Size = new System.Drawing.Size(150, 20);
        this.txtPassword.TabIndex = 13;
        this.txtPassword.UseSystemPasswordChar = true;
        // 
        // btnConnect
        // 
        this.btnConnect.Location = new System.Drawing.Point(260, 10);
        this.btnConnect.Name = "btnConnect";
        this.btnConnect.Size = new System.Drawing.Size(75, 23);
        this.btnConnect.TabIndex = 6;
        this.btnConnect.Text = "Connect";
        this.btnConnect.UseVisualStyleBackColor = true;
        this.btnConnect.Click += new System.EventHandler(this.BtnConnect_Click);
        // 
        // txtProfileName
        // 
        this.txtProfileName.Location = new System.Drawing.Point(90, 40);
        this.txtProfileName.Name = "txtProfileName";
        this.txtProfileName.Size = new System.Drawing.Size(150, 20);
        this.txtProfileName.TabIndex = 4;
        this.txtProfileName.Text = "default";
        // 
        // btnSaveProfile
        // 
        this.btnSaveProfile.Location = new System.Drawing.Point(260, 38);
        this.btnSaveProfile.Name = "btnSaveProfile";
        this.btnSaveProfile.Size = new System.Drawing.Size(75, 23);
        this.btnSaveProfile.TabIndex = 5;
        this.btnSaveProfile.Text = "Save";
        this.btnSaveProfile.UseVisualStyleBackColor = true;
        this.btnSaveProfile.Click += new System.EventHandler(this.BtnSaveProfile_Click);
        // 
        // cmbProfiles
        // 
        // cmbProfiles removed from UI
        // 
        // btnLoadProfile
        // 
        this.btnLoadProfile.Location = new System.Drawing.Point(260, 66);
        this.btnLoadProfile.Name = "btnLoadProfile";
        this.btnLoadProfile.Size = new System.Drawing.Size(75, 23);
        this.btnLoadProfile.TabIndex = 6;
        this.btnLoadProfile.Text = "Load";
        this.btnLoadProfile.UseVisualStyleBackColor = true;
        this.btnLoadProfile.Click += new System.EventHandler(this.BtnLoadProfile_Click);
        // 
        // btnOn
        // 
        this.btnOn.Location = new System.Drawing.Point(90, 170);
        this.btnOn.Name = "btnOn";
        this.btnOn.Size = new System.Drawing.Size(60, 30);
        this.btnOn.TabIndex = 7;
        this.btnOn.Text = "ON";
        this.btnOn.UseVisualStyleBackColor = true;
        this.btnOn.Click += new System.EventHandler(this.BtnOn_Click);
        // 
        // btnOff
        // 
        this.btnOff.Location = new System.Drawing.Point(180, 170);
        this.btnOff.Name = "btnOff";
        this.btnOff.Size = new System.Drawing.Size(60, 30);
        this.btnOff.TabIndex = 8;
        this.btnOff.Text = "OFF";
        this.btnOff.UseVisualStyleBackColor = true;
        this.btnOff.Click += new System.EventHandler(this.BtnOff_Click);
        // 
        // lblDim
        // 
        this.lblDim.AutoSize = true;
        this.lblDim.Location = new System.Drawing.Point(12, 215);
        this.lblDim.Name = "lblDim";
        this.lblDim.Size = new System.Drawing.Size(54, 13);
        this.lblDim.TabIndex = 14;
        this.lblDim.Text = "Dim (0-255)";
        // 
        // trackDim
        // 
        this.trackDim.Location = new System.Drawing.Point(90, 210);
        this.trackDim.Maximum = 255;
        this.trackDim.Minimum = 0;
        this.trackDim.Name = "trackDim";
        this.trackDim.Size = new System.Drawing.Size(220, 45);
        this.trackDim.TabIndex = 15;
        this.trackDim.TickStyle = System.Windows.Forms.TickStyle.None;
        this.trackDim.Value = 128;
        this.trackDim.Scroll += new System.EventHandler(this.TrackDim_Scroll);
        // 
        // lblDimValue
        // 
        this.lblDimValue.AutoSize = true;
        this.lblDimValue.Location = new System.Drawing.Point(320, 215);
        this.lblDimValue.Name = "lblDimValue";
        this.lblDimValue.Size = new System.Drawing.Size(35, 13);
        this.lblDimValue.TabIndex = 16;
        this.lblDimValue.Text = "128";
        // 
        // btnSetDim
        // 
        this.btnSetDim.Location = new System.Drawing.Point(360, 210);
        this.btnSetDim.Name = "btnSetDim";
        this.btnSetDim.Size = new System.Drawing.Size(75, 23);
        this.btnSetDim.TabIndex = 17;
        this.btnSetDim.Text = "Set Dim";
        this.btnSetDim.UseVisualStyleBackColor = true;
        this.btnSetDim.Click += new System.EventHandler(this.BtnSetDim_Click);
        // 
        // lblDevice1
        // 
        this.lblDevice1 = new System.Windows.Forms.Label();
        this.lblDevice1.AutoSize = true;
        this.lblDevice1.Location = new System.Drawing.Point(12, 155);
        this.lblDevice1.Name = "lblDevice1";
        this.lblDevice1.Size = new System.Drawing.Size(60, 13);
        this.lblDevice1.TabIndex = 6;
        this.lblDevice1.Text = "Device 1";
        // prefills from saved profile
        try { this.txtBroker.Text = SwitchHardware.mqttBroker ?? SwitchHardware.mqttBrokerDefault; } catch { }
        try { this.txtPort.Text = (SwitchHardware.mqttPort != 0 ? SwitchHardware.mqttPort : SwitchHardware.mqttPortDefault).ToString(); } catch { }
        try { this.txtTopic.Text = SwitchHardware.mqttTopic ?? SwitchHardware.mqttTopicDefault; } catch { }
        try { this.txtUser.Text = SwitchHardware.mqttUser ?? string.Empty; } catch { }

        // 
        // lblDevice2
        // 
        this.lblDevice2.AutoSize = true;
        this.lblDevice2.Location = new System.Drawing.Point(12, 275);
        this.lblDevice2.Name = "lblDevice2";
        this.lblDevice2.Size = new System.Drawing.Size(60, 13);
        this.lblDevice2.TabIndex = 19;
        this.lblDevice2.Text = "Device 2";
        // 
        // btnOn2
        // 
        this.btnOn2.Location = new System.Drawing.Point(90, 290);
        this.btnOn2.Name = "btnOn2";
        this.btnOn2.Size = new System.Drawing.Size(60, 30);
        this.btnOn2.TabIndex = 20;
        this.btnOn2.Text = "ON";
        this.btnOn2.UseVisualStyleBackColor = true;
        this.btnOn2.Click += new System.EventHandler(this.BtnOn2_Click);
        // 
        // btnOff2
        // 
        this.btnOff2.Location = new System.Drawing.Point(180, 290);
        this.btnOff2.Name = "btnOff2";
        this.btnOff2.Size = new System.Drawing.Size(60, 30);
        this.btnOff2.TabIndex = 21;
        this.btnOff2.Text = "OFF";
        this.btnOff2.UseVisualStyleBackColor = true;
        this.btnOff2.Click += new System.EventHandler(this.BtnOff2_Click);
        // 
        // trackDim2
        // 
        this.trackDim2.Location = new System.Drawing.Point(90, 330);
        this.trackDim2.Maximum = 255;
        this.trackDim2.Minimum = 0;
        this.trackDim2.Name = "trackDim2";
        this.trackDim2.Size = new System.Drawing.Size(220, 45);
        this.trackDim2.TabIndex = 22;
        this.trackDim2.TickStyle = System.Windows.Forms.TickStyle.None;
        this.trackDim2.Value = 128;
        this.trackDim2.Scroll += new System.EventHandler(this.TrackDim2_Scroll);
        // 
        // lblDimValue2
        // 
        this.lblDimValue2.AutoSize = true;
        this.lblDimValue2.Location = new System.Drawing.Point(320, 335);
        this.lblDimValue2.Name = "lblDimValue2";
        this.lblDimValue2.Size = new System.Drawing.Size(35, 13);
        this.lblDimValue2.TabIndex = 23;
        this.lblDimValue2.Text = "128";
        // 
        // btnSetDim2
        // 
        this.btnSetDim2.Location = new System.Drawing.Point(360, 330);
        this.btnSetDim2.Name = "btnSetDim2";
        this.btnSetDim2.Size = new System.Drawing.Size(75, 23);
        this.btnSetDim2.TabIndex = 24;
        this.btnSetDim2.Text = "Set Dim";
        this.btnSetDim2.UseVisualStyleBackColor = true;
        this.btnSetDim2.Click += new System.EventHandler(this.BtnSetDim2_Click);
        // 
        // lblStatus
        // 
        this.lblStatus.AutoSize = true;
        this.lblStatus.Location = new System.Drawing.Point(12, 375);
        this.lblStatus.Name = "lblStatus";
        this.lblStatus.Size = new System.Drawing.Size(37, 13);
        this.lblStatus.TabIndex = 9;
        this.lblStatus.Text = "Stato:";
        // 
        // txtLog
        // 
        this.txtLog.Location = new System.Drawing.Point(12, 395);
        this.txtLog.Name = "txtLog";
        this.txtLog.Size = new System.Drawing.Size(428, 120);
        this.txtLog.Multiline = true;
        this.txtLog.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
        this.txtLog.ReadOnly = true;
        this.txtLog.TabIndex = 18;
        // 
        // MqttSwitchForm
        // 
        this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
        this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
        this.ClientSize = new System.Drawing.Size(460, 540);
        this.Controls.Add(this.txtLog);
        this.Controls.Add(this.txtProfileName);
        this.Controls.Add(this.btnSaveProfile);
        // cmbProfiles removed from Controls
        this.Controls.Add(this.btnLoadProfile);
        this.Controls.Add(this.lblDevice1);
        this.Controls.Add(this.lblStatus);
        this.Controls.Add(this.btnSetDim2);
        this.Controls.Add(this.lblDimValue2);
        this.Controls.Add(this.trackDim2);
        this.Controls.Add(this.btnOff2);
        this.Controls.Add(this.btnOn2);
        this.Controls.Add(this.lblDevice2);
        this.Controls.Add(this.btnOff);
        this.Controls.Add(this.btnOn);
        this.Controls.Add(this.btnSetDim);
        this.Controls.Add(this.lblDimValue);
        this.Controls.Add(this.trackDim);
        this.Controls.Add(this.lblDim);
        this.Controls.Add(this.btnConnect);
        this.Controls.Add(this.txtPassword);
        this.Controls.Add(this.lblPassword);
        this.Controls.Add(this.txtUser);
        this.Controls.Add(this.lblUser);
        this.Controls.Add(this.txtTopic);
        this.Controls.Add(this.lblTopic);
        this.Controls.Add(this.txtPort);
        this.Controls.Add(this.lblPort);
        this.Controls.Add(this.txtBroker);
        this.Controls.Add(this.lblBroker);
        this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
        this.MaximizeBox = false;
        this.MinimizeBox = false;
        this.Name = "MqttSwitchForm";
        this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
        this.Text = "MQTT Switch";
        this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.MqttSwitchForm_FormClosing);
        this.ResumeLayout(false);
        this.PerformLayout();
    }

    private async void BtnConnect_Click(object sender, EventArgs e)
    {
        btnConnect.Enabled = false;
        lblStatus.Text = "Connessione...";
        Exception connectException = null;
        try
        {
            var host = txtBroker.Text.Trim();
            int port = int.TryParse(txtPort.Text.Trim(), out var p) ? p : 1883;
            var user = txtUser.Text?.Trim();
            var pass = txtPassword.Text ?? null;

            // Run the blocking connect call on a background thread to avoid freezing the UI
            var connectTask = System.Threading.Tasks.Task.Run(() =>
            {
                mqttClient?.Dispose();
                mqttClient = new SimpleMqttClient(host, port);
                mqttClient.Connect(null, 60, string.IsNullOrEmpty(user) ? null : user, string.IsNullOrEmpty(pass) ? null : pass,
                    (msg) =>
                    {
                        try
                        {
                            this.Invoke((Action)(() => lblStatus.Text = msg));
                        }
                        catch { }
                    });
            });

            // Wait with timeout
            var timeout = System.Threading.Tasks.Task.Delay(10000); // 10s timeout
            var finished = await System.Threading.Tasks.Task.WhenAny(connectTask, timeout);
            if (finished != connectTask)
            {
                // Timeout
                try { mqttClient?.Dispose(); } catch { }
                lblStatus.Text = "Timeout connessione";
                System.Windows.Forms.MessageBox.Show("Connessione scaduta (timeout). Verifica broker/porta.", "Timeout", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                return;
            }

            // Persist credentials to profile for next run
            try
            {
                SwitchHardware.mqttBroker = host;
                SwitchHardware.mqttPort = port;
                SwitchHardware.mqttTopic = txtTopic.Text.Trim();
                SwitchHardware.mqttUser = string.IsNullOrEmpty(user) ? null : user;
                SwitchHardware.mqttPassword = string.IsNullOrEmpty(pass) ? null : pass;
                try { SwitchHardware.WriteProfile(); } catch { }
            }
            catch { }

            // Propagate any exception from the connectTask
            await connectTask;

            lblStatus.Text = "Connesso";
            // Start SimpleMqttClient subscriptions to receive status messages
            try
            {
                // set message handler
                mqttClient.OnMessageReceived = (topicReceived, payloadReceived) =>
                {
                    try
                    {
                        // ignore messages published by this driver
                        if (!string.IsNullOrEmpty(payloadReceived) && payloadReceived.Contains(SwitchHardware.driverClientId)) return;
                        AppendLog($"RECV -> {topicReceived} : {payloadReceived}");
                        HandleIncomingMessage(topicReceived, payloadReceived);
                    }
                    catch { }
                };

                var topicCmd = txtTopic.Text.Trim();
                var topicStatus = topicCmd.Contains("switch") ? topicCmd.Replace("switch", "status") : topicCmd + "/status";
                try { mqttClient.Subscribe(topicStatus); } catch (Exception ex) { AppendLog($"Subscribe error {topicStatus}: {ex}"); }
                try { mqttClient.Subscribe(topicCmd); } catch (Exception ex) { AppendLog($"Subscribe error {topicCmd}: {ex}"); }
                AppendLog($"Subscribed to {topicCmd} and {topicStatus} (SimpleMqttClient)");
            }
            catch (Exception exSub)
            {
                AppendLog($"Subscribe setup error: {exSub}");
            }
        }
        catch (Exception ex)
        {
            connectException = ex;
            lblStatus.Text = "Errore";
            System.Windows.Forms.MessageBox.Show(ex.ToString(), "Errore MQTT", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
        }
        finally
        {
            btnConnect.Enabled = true;
        }
    }

    private void BtnOn_Click(object sender, EventArgs e)
    {
        try
        {
            if (mqttClient == null) throw new InvalidOperationException("Client non connesso");
            // Visual feedback: ON button green, OFF reset
            try { btnOn.BackColor = System.Drawing.Color.LimeGreen; btnOn.ForeColor = System.Drawing.Color.White; } catch { }
            try { btnOff.BackColor = System.Drawing.SystemColors.Control; btnOff.ForeColor = System.Drawing.Color.Black; } catch { }

            var topic = txtTopic.Text.Trim();
            var dimVal = trackDim?.Value ?? 0;
            var payload = $"{{\"source\":\"driver\",\"clientId\":\"{SwitchHardware.driverClientId}\",\"state\":\"ON\",\"dimmer\":{dimVal},\"device\":1}}";
            mqttClient.Publish(topic, payload);
            AppendLog($"PUBLISH -> {topic} : {payload}");
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show(ex.Message, "Errore MQTT", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
        }
    }

    private void BtnOff_Click(object sender, EventArgs e)
    {
        try
        {
            if (mqttClient == null) throw new InvalidOperationException("Client non connesso");
            // Visual feedback: OFF button red, ON reset
            try { btnOff.BackColor = System.Drawing.Color.Red; btnOff.ForeColor = System.Drawing.Color.White; } catch { }
            try { btnOn.BackColor = System.Drawing.SystemColors.Control; btnOn.ForeColor = System.Drawing.Color.Black; } catch { }

            var topic = txtTopic.Text.Trim();
            var dimVal = trackDim?.Value ?? 0;
            var payload = $"{{\"source\":\"driver\",\"clientId\":\"{SwitchHardware.driverClientId}\",\"state\":\"OFF\",\"dimmer\":{dimVal},\"device\":1}}";
            mqttClient.Publish(topic, payload);
            AppendLog($"PUBLISH -> {topic} : {payload}");
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show(ex.Message, "Errore MQTT", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
        }
    }

    private void TrackDim_Scroll(object sender, EventArgs e)
    {
        try
        {
            lblDimValue.Text = trackDim.Value.ToString();
        }
        catch { }
    }

    private void BtnSetDim_Click(object sender, EventArgs e)
    {
        try
        {
            if (mqttClient == null) throw new InvalidOperationException("Client non connesso");
            int val = trackDim.Value;
            // Send dim value together with current state as JSON payload
            var topic = txtTopic.Text.Trim();
            var state = GetCurrentState();
            var payload = $"{{\"source\":\"driver\",\"clientId\":\"{SwitchHardware.driverClientId}\",\"state\":\"{state}\",\"dimmer\":{val},\"device\":1}}";
            mqttClient.Publish(topic, payload);
            AppendLog($"PUBLISH -> {topic} : {payload}");
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show(ex.Message, "Errore MQTT", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
        }
    }

    private string GetCurrentState()
    {
        try
        {
            // Determine state from button colors
            if (btnOn.BackColor == System.Drawing.Color.LimeGreen)
                return "ON";
            if (btnOff.BackColor == System.Drawing.Color.Red)
                return "OFF";
        }
        catch { }
        return "UNKNOWN";
    }

    private void AppendLog(string line)
    {
        try
        {
            var text = $"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}";
            if (this.txtLog.InvokeRequired)
            {
                this.txtLog.Invoke((Action)(() => this.txtLog.AppendText(text)));
            }
            else
            {
                this.txtLog.AppendText(text);
            }
        }
        catch { }
    }

    /// <summary>
    /// Handle incoming MQTT JSON-ish messages in a lightweight way to update UI state.
    /// This uses simple regex extraction to avoid adding JSON dependencies.
    /// </summary>
    /// <param name="topic">Topic received</param>
    /// <param name="payload">Payload received</param>
    private void HandleIncomingMessage(string topic, string payload)
    {
        try
        {
            if (string.IsNullOrEmpty(payload)) return;
            // Extract device id: "device":<n>
            var mDevice = Regex.Match(payload, "\"device\"\\s*:\\s*(\\d+)");
            int device = mDevice.Success ? int.Parse(mDevice.Groups[1].Value) : 0;
            // Extract state: "state":"ON" or "state":"OFF"
            var mState = Regex.Match(payload, "\"state\"\\s*:\\s*\"(ON|OFF)\"", RegexOptions.IgnoreCase);
            var state = mState.Success ? mState.Groups[1].Value.ToUpper() : null;
            // Extract dimmer: "dimmer":<n>
            var mDim = Regex.Match(payload, "\"dimmer\"\\s*:\\s*(\\d+)");
            int dim = mDim.Success ? int.Parse(mDim.Groups[1].Value) : -1;

            // Update UI on UI thread
            if (this.IsHandleCreated)
            {
                this.Invoke((Action)(() =>
                {
                    try
                    {
                        if (device == 1)
                        {
                            if (state == "ON")
                            {
                                try { btnOn.BackColor = System.Drawing.Color.LimeGreen; btnOn.ForeColor = System.Drawing.Color.White; } catch { }
                                try { btnOff.BackColor = System.Drawing.SystemColors.Control; btnOff.ForeColor = System.Drawing.Color.Black; } catch { }
                            }
                            else if (state == "OFF")
                            {
                                try { btnOff.BackColor = System.Drawing.Color.Red; btnOff.ForeColor = System.Drawing.Color.White; } catch { }
                                try { btnOn.BackColor = System.Drawing.SystemColors.Control; btnOn.ForeColor = System.Drawing.Color.Black; } catch { }
                            }
                            if (dim >= 0)
                            {
                                try { trackDim.Value = Math.Min(trackDim.Maximum, Math.Max(trackDim.Minimum, dim)); lblDimValue.Text = trackDim.Value.ToString(); } catch { }
                            }
                        }
                        else if (device == 2)
                        {
                            if (state == "ON")
                            {
                                try { btnOn2.BackColor = System.Drawing.Color.LimeGreen; btnOn2.ForeColor = System.Drawing.Color.White; } catch { }
                                try { btnOff2.BackColor = System.Drawing.SystemColors.Control; btnOff2.ForeColor = System.Drawing.Color.Black; } catch { }
                            }
                            else if (state == "OFF")
                            {
                                try { btnOff2.BackColor = System.Drawing.Color.Red; btnOff2.ForeColor = System.Drawing.Color.White; } catch { }
                                try { btnOn2.BackColor = System.Drawing.SystemColors.Control; btnOn2.ForeColor = System.Drawing.Color.Black; } catch { }
                            }
                            if (dim >= 0)
                            {
                                try { trackDim2.Value = Math.Min(trackDim2.Maximum, Math.Max(trackDim2.Minimum, dim)); lblDimValue2.Text = trackDim2.Value.ToString(); } catch { }
                            }
                        }
                    }
                    catch { }
                }));
            }
        }
        catch { }
    }

    private void MqttSwitchForm_FormClosing(object sender, System.Windows.Forms.FormClosingEventArgs e)
    {
        try { mqttNetClient?.DisconnectAsync().Wait(2000); } catch { }
        try { mqttNetClient?.Dispose(); } catch { }
        mqttClient?.Dispose();
    }

    private void BtnSaveProfile_Click(object sender, EventArgs e)
    {
        try
        {
            var name = (txtProfileName.Text ?? "default").Trim();
            if (string.IsNullOrEmpty(name)) name = "default";
            // Save under profile name in HKCU registry to avoid ASCOM registration requirement
            try
            {
                using (var baseKey = Registry.CurrentUser.CreateSubKey("Software\\ScarzellaDewManager\\MqttProfiles\\" + name))
                {
                    // Capture values to avoid reading controls multiple times
                    var brokerVal = (txtBroker.Text ?? string.Empty).Trim();
                    var portVal = (txtPort.Text ?? string.Empty).Trim();
                    var topicVal = (txtTopic.Text ?? string.Empty).Trim();
                    var userVal = (txtUser.Text ?? string.Empty).Trim();
                    var passVal = txtPassword.Text ?? string.Empty;

                    baseKey.SetValue("Broker", brokerVal, RegistryValueKind.String);
                    baseKey.SetValue("Port", portVal, RegistryValueKind.String);
                    baseKey.SetValue("Topic", topicVal, RegistryValueKind.String);
                    baseKey.SetValue("User", userVal, RegistryValueKind.String);
                    // Protect password using DPAPI
                    try
                    {
                        var bytes = System.Text.Encoding.UTF8.GetBytes(passVal);
                        var protectedBytes = DpapiProtect(bytes);
                        var encoded = Convert.ToBase64String(protectedBytes);
                        baseKey.SetValue("Password", encoded, RegistryValueKind.String);
                    }
                    catch
                    {
                        // Fallback to plain text if DPAPI not available
                        baseKey.SetValue("Password", passVal, RegistryValueKind.String);
                    }

                    AppendLog($"Saved profile '{name}': Broker='{brokerVal}', Port='{portVal}', Topic='{topicVal}', User='{userVal}'");
                }
                // maintain profiles list
                using (var listKey = Registry.CurrentUser.CreateSubKey("Software\\ScarzellaDewManager\\"))
                {
                    var list = (listKey.GetValue("MqttProfilesList") as string) ?? string.Empty;
                    var items = new List<string>(list.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                    if (!items.Contains(name)) items.Add(name);
                    listKey.SetValue("MqttProfilesList", string.Join(";", items), RegistryValueKind.String);
                }
            }
            catch (Exception rex)
            {
                AppendLog($"Registry save error: {rex}");
            }
            AppendLog($"Profile '{name}' saved");
            LoadProfileList();
        }
        catch (Exception ex)
        {
            AppendLog($"Save profile error: {ex}");
        }
    }

    private void BtnLoadProfile_Click(object sender, EventArgs e)
    {
        try
        {
            var name = (txtProfileName.Text ?? "default").Trim();
            if (string.IsNullOrEmpty(name)) name = "default";
            try
            {
                using (var baseKey = Registry.CurrentUser.OpenSubKey("Software\\ScarzellaDewManager\\MqttProfiles\\" + name))
                {
                    if (baseKey != null)
                    {
                        txtBroker.Text = (baseKey.GetValue("Broker") as string) ?? SwitchHardware.mqttBrokerDefault;
                        txtPort.Text = (baseKey.GetValue("Port") as string) ?? SwitchHardware.mqttPortDefault.ToString();
                        txtTopic.Text = (baseKey.GetValue("Topic") as string) ?? SwitchHardware.mqttTopicDefault;
                        txtUser.Text = (baseKey.GetValue("User") as string) ?? string.Empty;
                        // Unprotect password
                        try
                        {
                            var stored = (baseKey.GetValue("Password") as string) ?? string.Empty;
                            if (!string.IsNullOrEmpty(stored))
                            {
                                try
                                {
                                    var protectedBytes = Convert.FromBase64String(stored);
                                    var bytes = DpapiUnprotect(protectedBytes);
                                    txtPassword.Text = System.Text.Encoding.UTF8.GetString(bytes);
                                }
                                catch
                                {
                                    // not base64 or unprotect failed, use raw value
                                    txtPassword.Text = stored;
                                }
                            }
                            else txtPassword.Text = string.Empty;
                        }
                        catch { txtPassword.Text = string.Empty; }
                    }
                    else
                    {
                        AppendLog($"Load: profile key not found at Software\\ScarzellaDewManager\\MqttProfiles\\{name}");
                        // try Wow6432Node path fallback
                        try
                        {
                            using (var altKey = Registry.CurrentUser.OpenSubKey("Software\\Wow6432Node\\ScarzellaDewManager\\MqttProfiles\\" + name))
                            {
                                if (altKey != null)
                                {
                                    txtBroker.Text = (altKey.GetValue("Broker") as string) ?? SwitchHardware.mqttBrokerDefault;
                                    txtPort.Text = (altKey.GetValue("Port") as string) ?? SwitchHardware.mqttPortDefault.ToString();
                                    txtTopic.Text = (altKey.GetValue("Topic") as string) ?? SwitchHardware.mqttTopicDefault;
                                    txtUser.Text = (altKey.GetValue("User") as string) ?? string.Empty;
                                    var stored = (altKey.GetValue("Password") as string) ?? string.Empty;
                                    if (!string.IsNullOrEmpty(stored))
                                    {
                                        try
                                        {
                                            var protectedBytes = Convert.FromBase64String(stored);
                                            var bytes = DpapiUnprotect(protectedBytes);
                                            txtPassword.Text = System.Text.Encoding.UTF8.GetString(bytes);
                                        }
                                        catch { txtPassword.Text = stored; }
                                    }
                                    AppendLog($"Loaded profile (Wow6432Node fallback): {name}");
                                }
                                else
                                {
                                    // enumerate available profiles for debugging
                                    try
                                    {
                                        using (var listKey = Registry.CurrentUser.OpenSubKey("Software\\ScarzellaDewManager"))
                                        {
                                            var list = (listKey?.GetValue("MqttProfilesList") as string) ?? string.Empty;
                                            AppendLog($"Available profiles from registry list: {list}");
                                        }
                                    }
                                    catch { }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception rex)
            {
                AppendLog($"Registry load error: {rex}");
            }
            AppendLog($"Profile '{name}' loaded");
        }
        catch (Exception ex)
        {
            AppendLog($"Load profile error: {ex}");
        }
    }

    private void LoadProfileList()
    {
        try
        {
            // No UI combo for profiles. If at least one saved profile exists, prefill txtProfileName with the first one.
            try
            {
                using (var listKey = Registry.CurrentUser.OpenSubKey("Software\\ScarzellaDewManager"))
                {
                    var list = (listKey?.GetValue("MqttProfilesList") as string) ?? string.Empty;
                    if (!string.IsNullOrEmpty(list))
                    {
                        var parts = list.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                        var first = (parts.Length > 0) ? parts[0] : null;
                        if (!string.IsNullOrEmpty(first) && string.IsNullOrEmpty(txtProfileName.Text)) txtProfileName.Text = first;
                    }
                }
            }
            catch { }
        }
        catch { }
    }

    // --- Device 2 handlers (instance) ---
    private void BtnOn2_Click(object sender, EventArgs e)
    {
        try
        {
            if (mqttClient == null) throw new InvalidOperationException("Client non connesso");
            try { btnOn2.BackColor = System.Drawing.Color.LimeGreen; btnOn2.ForeColor = System.Drawing.Color.White; } catch { }
            try { btnOff2.BackColor = System.Drawing.SystemColors.Control; btnOff2.ForeColor = System.Drawing.Color.Black; } catch { }

            var topic = txtTopic.Text.Trim();
            var dimVal = trackDim2?.Value ?? 0;
            var payload = $"{{\"source\":\"driver\",\"clientId\":\"{SwitchHardware.driverClientId}\",\"state\":\"ON\",\"dimmer\":{dimVal},\"device\":2}}";
            mqttClient.Publish(topic, payload);
            AppendLog($"PUBLISH -> {topic} : {payload}");
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show(ex.Message, "Errore MQTT", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
        }
    }

    private void BtnOff2_Click(object sender, EventArgs e)
    {
        try
        {
            if (mqttClient == null) throw new InvalidOperationException("Client non connesso");
            try { btnOff2.BackColor = System.Drawing.Color.Red; btnOff2.ForeColor = System.Drawing.Color.White; } catch { }
            try { btnOn2.BackColor = System.Drawing.SystemColors.Control; btnOn2.ForeColor = System.Drawing.Color.Black; } catch { }

            var topic = txtTopic.Text.Trim();
            var dimVal = trackDim2?.Value ?? 0;
            var payload = $"{{\"source\":\"driver\",\"clientId\":\"{SwitchHardware.driverClientId}\",\"state\":\"OFF\",\"dimmer\":{dimVal},\"device\":2}}";
            mqttClient.Publish(topic, payload);
            AppendLog($"PUBLISH -> {topic} : {payload}");
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show(ex.Message, "Errore MQTT", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
        }
    }

    private void TrackDim2_Scroll(object sender, EventArgs e)
    {
        try
        {
            lblDimValue2.Text = trackDim2.Value.ToString();
        }
        catch { }
    }

    private void BtnSetDim2_Click(object sender, EventArgs e)
    {
        try
        {
            if (mqttClient == null) throw new InvalidOperationException("Client non connesso");
            int val = trackDim2.Value;
            var topic = txtTopic.Text.Trim();
            var state = GetCurrentState2();
            var payload = $"{{\"source\":\"driver\",\"clientId\":\"{SwitchHardware.driverClientId}\",\"state\":\"{state}\",\"dimmer\":{val},\"device\":2}}";
            mqttClient.Publish(topic, payload);
            AppendLog($"PUBLISH -> {topic} : {payload}");
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show(ex.Message, "Errore MQTT", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
        }
    }

    private string GetCurrentState2()
    {
        try
        {
            if (btnOn2.BackColor == System.Drawing.Color.LimeGreen)
                return "ON";
            if (btnOff2.BackColor == System.Drawing.Color.Red)
                return "OFF";
        }
        catch { }
        return "UNKNOWN";
    }
}
}

