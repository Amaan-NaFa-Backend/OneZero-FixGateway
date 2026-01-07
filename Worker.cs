using Microsoft.Extensions.Hosting;
using QuickFix;
using QuickFix.Transport;
using System.Threading;
using System.Threading.Tasks;
using QuickFix.Store;
using QuickFix.Logger;
using System.Collections.Generic;

namespace Jetfyx.FixGateway
{
    public class Worker : BackgroundService
    {
        // 1. Keep a list of active sessions so we can stop them later
        private readonly List<SocketInitiator> _initiators = new List<SocketInitiator>();

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var app = new FixApplication();

            // 2. Start Sessions and add to our list
            StartFixSession("FixConfig/quote.cfg", app);
           // StartFixSession("FixConfig/trade.cfg", app);

            // 3. Wait here until Ctrl+C is pressed
            while (!stoppingToken.IsCancellationRequested)
            {
                Thread.Sleep(1000);
            }

            // 4. CLEAN SHUTDOWN (This runs when you press Ctrl+C)
            Console.WriteLine("--> [SYSTEM] Shutdown Signal Received! Sending Logout (35=5)...");
            foreach (var initiator in _initiators)
            {
                try
                {
                    if (initiator != null)
                    {
                        initiator.Stop(); // This sends the FIX Logout message
                    }
                }
                catch(Exception ex)
                {
                    Console.WriteLine($"Error stopping initiator: {ex.Message}");
                }
            }
            Console.WriteLine("--> [SYSTEM] Logout.");

            return Task.CompletedTask;
        }

        private void StartFixSession(string configPath, FixApplication app)
        {
            try
            {
                var settings = new SessionSettings(configPath);
                var storeFactory = new FileStoreFactory(settings);
                var logFactory = new FileLogFactory(settings);
                var initiator = new SocketInitiator(app, storeFactory, settings, logFactory);

                initiator.Start();

                // Add to list so we can stop it later
                _initiators.Add(initiator);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Failed to start session {configPath}: {ex.Message}");
            }
        }
    }
}

 
