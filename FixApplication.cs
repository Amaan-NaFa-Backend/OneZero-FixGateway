using QuickFix;
using QuickFix.Fields;
using System;
using QuickFix.FIX44; 
using StackExchange.Redis;
using Newtonsoft.Json;




namespace Jetfyx.FixGateway

{

    public class FixApplication : MessageCracker, IApplication

    {

	    private ConnectionMultiplexer _redis = null!;
            private ISubscriber _pub = null!;
            private bool _isRedisConnected = false;




        public void OnCreate(SessionID sessionID)

        { 

            Console.WriteLine($"[FIX] Session created: {sessionID}");


	    try
            {
                // Connect to the local Redis server on the VM
                _redis = ConnectionMultiplexer.Connect("localhost,password=JetFyx2026!,abortConnect=false");
                _pub = _redis.GetSubscriber();
                _isRedisConnected = true;

                Console.WriteLine("[REDIS]  Connected successfully!");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[REDIS ERROR]  Could not connect: {ex.Message}");
                _isRedisConnected = false;
            }


        }
 

               

	public void OnLogon(SessionID sessionID)
{
    Console.WriteLine($"[FIX] LOGON SUCCESS: {sessionID}");

    if (sessionID.SenderCompID == "Jetfyx_Q")
    {
        // --- THE MASTER PRODUCTION LIST (ALL 64 SYMBOLS) ---
        var symbolList = new List<string>
        {
            // 1. FX MAJORS
             //"EURUSD", "USDJPY", "GBPUSD", "USDCHF", "AUDUSD", "NZDUSD", "USDCAD",
	     // "EURUSD", "USDJPY",

            // 2. FX MINORS
            //"AUDCAD", "AUDCHF", "AUDJPY", "CADCHF", "CADJPY", "CHFJPY",
            //"EURAUD", "EURCAD", "EURCHF", "EURGBP", "EURJPY", "EURNZD", "GBPAUD",
            //"GBPCAD", "GBPCHF", "GBPJPY", "GBPNZD", "NZDCAD", "NZDCHF", "NZDJPY",

            // 3. FX EXOTICS
            //"USDCZK", "USDDKK", "USDHKD", "USDHUF", "USDMXN", "USDNOK",
            //"USDPLN", "USDSGD", "USDSEK", "USDZAR",

            // 4. METALS
            //"XAUUSD", "XAGUSD",

            // 5. ENERGIES (OIL)
            //"WTI", "BRENT",

            // 6. INDICES
              //"AUS200", "ESP35", "FRA40", "GER30",
            //"JP225", "UK100", "US30", 
	    "NAS100"
	    
        };

        Console.WriteLine($">>>  SENDING FULL MARKET SUBSCRIPTION ({symbolList.Count} SYMBOLS)...");

        foreach (var symbol in symbolList)
        {
            var reqID = "REQ_" + symbol + "_" + DateTime.Now.Ticks;

            var mdReq = new MarketDataRequest(
                new MDReqID(reqID),
                new SubscriptionRequestType('1'), // Snapshot + Updates
                new MarketDepth(1)
            );
            mdReq.SetField(new MDUpdateType(0));

            // Bid + Ask
            var entryTypes = new MarketDataRequest.NoMDEntryTypesGroup();
            entryTypes.Set(new MDEntryType('0'));
            mdReq.AddGroup(entryTypes);
            entryTypes.Set(new MDEntryType('1'));
            mdReq.AddGroup(entryTypes);

            // Symbol
            var symGroup = new MarketDataRequest.NoRelatedSymGroup();
            symGroup.Set(new Symbol(symbol));
            mdReq.AddGroup(symGroup);

            // Send
            Session.SendToTarget(mdReq, sessionID);

            // 20ms delay is enough to prevent a network spike, but fast enough to finish in 1 second
            System.Threading.Thread.Sleep(20);
        }
    }
}







        public void OnLogout(SessionID sessionID)

        {

            Console.WriteLine($"[FIX] Logout: {sessionID}");

        }
 
        public void ToAdmin(QuickFix.Message message, SessionID sessionID)
       	{
              
		if(message.Header.GetString(Tags.MsgType)== "A")
		{



                   message.SetField(new QuickFix.Fields.EncryptMethod(0));

		   message.SetField(new QuickFix.Fields.HeartBtInt(30));
	 	   message.SetField(new QuickFix.Fields.Password("j76ZE41Y"));		   

		

         
               if(sessionID.SenderCompID.EndsWith("Q"))
	       {
		       message.SetField(new QuickFix.Fields.ResetSeqNumFlag(true));
	       }

	     }
	}

             	
 
        public void FromAdmin(QuickFix.Message message, SessionID sessionID) { 
	
		Console.WriteLine($"[FIX][ADMIN] {message}");
	
	}
 
        public void ToApp(QuickFix.Message message, SessionID sessionID) {
		Console.WriteLine($"[OUTGOING] {message}");
	}
 
        public void FromApp(QuickFix.Message message, SessionID sessionID)

        {

            Crack(message, sessionID);

        }






         // HANDLER 1: MARKET DATA (PRICE UPDATE) -> PUBLISH TO REDIS
         // ---------------------------------------------------------
       public void OnMessage(QuickFix.FIX44.MarketDataSnapshotFullRefresh msg, SessionID sessionID)
      {
         try
        {
        string symbol = msg.Symbol.Value;
        
        // Variables to hold the data
        decimal bid = 0;
        decimal ask = 0;
        decimal bidVol = 0; // New: Bid Volume
        decimal askVol = 0; // New: Ask Volume

        // --- 1. EXTRACT DATA (Safely Loop through Group) ---
        int entryCount = msg.NoMDEntries.Value;
        var group = new QuickFix.FIX44.MarketDataSnapshotFullRefresh.NoMDEntriesGroup();

        for (int i = 1; i <= entryCount; i++)
        {
            msg.GetGroup(i, group); // Get the specific entry
            
            // Check Entry Type: '0'=Bid, '1'=Ask
            char type = group.MDEntryType.Value;

            if (type == '0') // BID
            {
                bid = group.MDEntryPx.Value;
                if (group.IsSetMDEntrySize()) 
                    bidVol = group.MDEntrySize.Value; // Get Volume
            }
            else if (type == '1') // ASK
            {
                ask = group.MDEntryPx.Value;
                if (group.IsSetMDEntrySize()) 
                    askVol = group.MDEntrySize.Value; // Get Volume
            }
        }

        // --- 2. PREPARE JSON DATA ---
        var pricePayload = new
        {
            s = symbol,      // Symbol
            b = bid,         // Bid Price
            a = ask,         // Ask Price
            bv = bidVol,     // Bid Volume (New)
            av = askVol,     // Ask Volume (New)
            t = DateTime.UtcNow // Time
        };

        string json = JsonConvert.SerializeObject(pricePayload);

        // --- 3. PUBLISH TO REDIS ---
        if (_isRedisConnected)
        {
            _pub.Publish(RedisChannel.Literal("market_data"), json);
             Console.WriteLine($"[PUB] {json}"); // Uncomment to debug
        }
        else
        {
            Console.WriteLine($"[NO REDIS] {json}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[ERROR] Processing Price: {ex.Message}");
    }
}










        public void OnMessage(QuickFix.FIX44.MarketDataRequestReject msg, SessionID sessionID)
        {

        string reason = msg.IsSetText() ? msg.Text.Value : "Unknown Reason";
        Console.WriteLine($"[ REJECT] The Server rejected our request. Reason: {reason}");


        }


             



         // HANDLER: QUOTE CANCEL (35=Z)
        // ---------------------------------------------------------
        // Requirement: Accept the cancel message without sending a Reject back.
        public void OnMessage(QuickFix.FIX44.QuoteCancel msg, SessionID sessionID)
        {
            //  Logging  by this  function.
	    
            string qid = msg.IsSetQuoteID() ? msg.QuoteID.Value : "UnknownID";
            Console.WriteLine($"[QUOTE CANCEL] Server cancelled QuoteID: {qid}");
        }

















    }

}

 

 
