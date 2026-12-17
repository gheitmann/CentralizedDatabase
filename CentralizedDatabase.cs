#region GPL License

//Mediaportal (http://www.team-mediaportal.com/) Plugin - CentralizedDatabase
//Copyright (C) 2015 Max Wimmelbacher
//
//This program is free software; you can redistribute it and/or
//modify it under the terms of the GNU General Public License
//as published by the Free Software Foundation; either version 2
//of the License, or (at your option) any later version.
//
//This program is distributed in the hope that it will be useful,
//but WITHOUT ANY WARRANTY; without even the implied warranty of
//MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
//GNU General Public License for more details.

//You should have received a copy of the GNU General Public License
//along with this program; if not, write to the Free Software
//Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA  02110-1301, USA.

#endregion

using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading;
using MediaPortal.GUI.Library;
using MediaPortal.Dialogs;
using MediaPortal.Player;
using MediaPortal.Video.Database;
using MediaPortal.Configuration;
using MediaPortal.Profile;
using MediaPortal.Services;
using MediaPortal.Plugins.MovingPictures;
using MediaPortal.Plugins.MovingPictures.MainUI;
using MediaPortal.Plugins.MovingPictures.Database;
using WindowPlugins.GUITVSeries;
using CentralizedDatabase.Configuration;
using CentralizedDatabase.Classes;
using System.Collections.Concurrent;
using Cornerstone.Database;
using Cornerstone.Database.Tables;
using Cornerstone.Database.CustomTypes;


namespace CentralizedDatabase
{
    [PluginIcons("CentralizedDatabase.Resources.CentralizedDatabaseEnabled.png", "CentralizedDatabase.Resources.CentralizedDatabaseDisabled.png")]

    public class CentralizedDatabase : GUIWindow, ISetupForm
    {

        #region Enumerations

        /// <summary>
        /// Enumeration of media types which are used to determine the correct databases to be updated.
        /// </summary>

        public enum EventType
        {
            Unknown = 0,
            StopOrChanged,
            Ended,
            Toggle,
            Update,
            Insert
        };

        public enum SyncObjectType
        {
            [Description("Unknown")]
            Unknown = 0,
            [Description("Video database")]
            Video_database,
            [Description("TVSeries database")]
            TVSeries_database,
            [Description("MovingPictures database")] 
            MovingPictures_database,
            [Description("SyncFolder")] 
            SyncFolder,
            [Description("SyncFolder (with deletions)")]
            SyncFolderWithDeletions
        };

        #endregion

        #region Declaration

        /// <summary>
        /// Instantiate attributes on object construction.
        /// mCurrentMediaType is set to "Unknown" because on plugin startup no playback should be running.
        /// </summary>

        private CentralizedDatabaseConfiguration mConfiguration;
        private Collection<SyncObject> colSyncObjects = new Collection<SyncObject>();
        private static int mWatchedPercentageVideoDatabase;
        private static bool mMarkWatchedFilesVideoDatabase;
        private static int mWatchedPercentageTVSeriesDatabase;
        private SyncObjectType CurrentSyncObjectType = SyncObjectType.Unknown;
        static ConcurrentQueue<SyncObjectEvent> SyncObjectsEventQueue = new ConcurrentQueue<SyncObjectEvent>();
        // Create the thread object. This does not start the thread.
        WorkerThread workerObject = new WorkerThread();
        Thread workerThread = null;
        private const int intEventRetrys = 3;
        private const int intEventRetryTimeSeconds = 120;

        // Settings from Media Portal
        // Instead of calling this line whenever we need some MP setting we only define it once
        // There isn't really a central MePo settings manager (or is there?)
        public static MediaPortal.Profile.Settings MediaPortalSettings
        {
            get
            {
                MediaPortal.Profile.Settings mpSettings = new MediaPortal.Profile.Settings(Config.GetFile(Config.Dir.Config, "MediaPortal.xml"));
                return mpSettings;
            }
        }

        //Loglevel
        public static Level LogLevel = Level.Information;

        // SyncObjectEvent will be used to trigger the workerthread that it should do something
        public class SyncObjectEvent
        {
            public EventType EventType;
            public DateTime dtNextCheck;
            public SyncObject SyncObject;
            public string strFileName;
            public int intWatched;
            public int intResumeTime;
            //Used for gPlayer Event or Moving Pictures userSettings update
            public byte[] bteResumeData;
            public string strCurrentFile;
            public int intResume_BDTitle;
            public double dDuration;
            public double dCurrentPosition;
            public bool bolIsDVDMenu;
            //Used for Moving Pictures
            public int? intnullID;
            public int? intnullUserID;
            public int? intnullUserRating;
            public int? intnullMovieID;
            public DateTime dtDateWatched;
            public int intResumePart;
            //When bolUse_gPlayer is true, gPlayer data will be added automatically when event is fired
            public bool bolUse_gPlayer;
            public int intRetrys;

            //Initializer -> set default values
            public SyncObjectEvent()
            {
                EventType = EventType.Unknown;
                dtNextCheck = DateTime.Now;
                SyncObject = new SyncObject();
                strFileName = "";
                intWatched = 0;
                intResumeTime = 0;
                bteResumeData = null;
                strCurrentFile = "";
                intResume_BDTitle = 0;
                dDuration = 0;
                dCurrentPosition = 0;
                bolIsDVDMenu = false;
                intnullID = 0;
                intnullUserID = 0;
                intnullUserRating = 0;
                intnullMovieID = 0;
                dtDateWatched = DateTime.Now;
                intResumePart = 0;
                bolUse_gPlayer = false;
                intRetrys = intEventRetrys;
            }

            //Initializer -> for clone of class
            public SyncObjectEvent(SyncObjectEvent source)
            {
                EventType = source.EventType;
                dtNextCheck = source.dtNextCheck;
                SyncObject = new SyncObject(source.SyncObject);
                strFileName = source.strFileName;
                intWatched = source.intWatched;
                intResumeTime = source.intResumeTime;
                bteResumeData = source.bteResumeData;
                strCurrentFile = source.strCurrentFile;
                intResume_BDTitle = source.intResume_BDTitle;
                dDuration = source.dDuration;
                dCurrentPosition = source.dCurrentPosition;
                bolIsDVDMenu = source.bolIsDVDMenu;
                intnullID = source.intnullID;
                intnullUserID = source.intnullUserID;
                intnullUserRating = source.intnullUserRating;
                intnullMovieID = source.intnullMovieID;
                dtDateWatched = source.dtDateWatched;
                intResumePart = source.intResumePart;
                bolUse_gPlayer = source.bolUse_gPlayer;
                intRetrys = source.intRetrys;
            }

        };

        // SyncObject will be used in an event to identify the SyncObjectType, Source and Dest FilePath
        public class SyncObject
        {
            public SyncObjectType SyncObjectType;
            public string strSourceFilePath;
            public string strDestFilePath;

            //Initializer -> set default values
            public SyncObject()
            {

                SyncObjectType = SyncObjectType.Unknown;
                strSourceFilePath = "";
                strDestFilePath = "";
            }

            //Initializer -> for clone of class
            public SyncObject(SyncObject source)
            {
                SyncObjectType = source.SyncObjectType;
                strSourceFilePath = source.strSourceFilePath;
                strDestFilePath = source.strDestFilePath;
            }
        };

        #endregion

        #region ISetupForm Members

        /// <summary>
        /// This region is providing the necessary attributes/methods required by Mediaportal for the plugin configuration.
        /// </summary>

        /// <summary>
        /// Returns the Author of the Plugin to Mediaportal
        /// </summary>
        /// <returns>The Author of the Plugin</returns>
        public string Author()
        {
            return "antihero05, pOpY";
        }

        /// <summary>
        /// Boolean that decides whether the plugin can be enabled or not
        /// </summary>
        /// <returns>The boolean answer</returns>
        public bool CanEnable()
        {
            return true;
        }

        /// <summary>
        /// Decides if the plugin is enabled by default
        /// </summary>
        /// <returns>The boolean answer</returns>
        public bool DefaultEnabled()
        {
            return true;
        }

        /// <summary>
        /// Description of the plugin
        /// </summary>
        /// <returns>The Description</returns>
        public string Description()
        {
            return "Process plugin to update the watched information for media across several databases.";
        }

        /// <summary>
        /// Returns the items for the plugin
        /// </summary>
        /// <param name="strButtonText">The Buttons Text</param>
        /// <param name="strButtonImage">The Buttons Image</param>
        /// <param name="strButtonImageFocus">The Buttons Focused Image</param>
        /// <param name="strPictureImage">The Picture Image</param>
        /// <returns></returns>
        public bool GetHome(out string strButtonText, out string strButtonImage, out string strButtonImageFocus, out string strPictureImage)
        {
            strButtonText = string.Empty;
            strButtonImage = string.Empty;
            strButtonImageFocus = string.Empty;
            strPictureImage = string.Empty;
            return false;
        }

        /// <summary>
        /// Gets the Window id accociated with the plugin
        /// </summary>
        /// <returns>The window id</returns>
        public int GetWindowId()
        {
            //will be needed that MediaPortal calls the DeInit() function on stopping
            //TODO: which id should we use here??
            return 5678;
        }

        /// <summary>
        /// Boolean asking if the plugin has a setup setting
        /// </summary>
        /// <returns>The Boolean answer</returns>
        public bool HasSetup()
        {
            return true;
        }

        /// <summary>
        /// The Name of the Plugin
        /// </summary>
        /// <returns>The Name of the Plugin</returns>
        public string PluginName()
        {
            return "CentralizedDatabase";
        }

        /// <summary>
        /// Shows the Plugins configuration window
        /// </summary>
        public void ShowPlugin()
        {
            var Config = new CentralizedDatabaseConfig();
            Config.Show();
        }

        #endregion

        #region GUIWindow Overrides

        /// <summary>
        /// Needed that MediaPortal calls the Init() function on startup
        /// </summary>

        public override int GetID
        {
            get
            {
                //TODO: which id should we use here??
                return 5678;
            }
        }

        #endregion

        #region Init & DeInit function

        /// <summary>
        /// This region is providing the necessary methods required by Mediaportal for interaction with the plugin.
        /// Configuration Loading and hooking on the events necessary to trigger plugin actions is done here.
        /// </summary>

        /// <summary>
        /// Starting Point
        /// </summary>
        /// 
        public override bool Init()
        {
            int intDBCount;

            Log.Info("CentralizedDatabase: Starting...");

            //Load Configuration
            intDBCount = LoadConfiguration();

            //Attach to the needed events
            AttachEvents();

            //Do we have any DBs confgiured and enabled?
            if (intDBCount > 0)
            {

                Log.Info("CentralizedDatabase: " + intDBCount.ToString() + " SyncObjects configured and enabled -> starting worker thread!");

                //Create the workerthread object
                workerThread = new Thread(workerObject.DoWork);

                // Start the worker thread.
                workerThread.Start();
            }
            else
            {
                //No databases configured or enabled -> dont start workerthread
                Log.Info("CentralizedDatabase: no SyncObjects configured and enabled -> we dont need an worker thread!");

                //Dettach to the needed events
                DettachEvents();

            }

            //Init OK
            return true;
        }

        /// <summary>
        /// End Point (Clean up)
        /// </summary>
        public override void DeInit()
        {
            Log.Info("CentralizedDatabase: Stopping");


            if (workerThread != null)
            {
                //We have started the worker thread and attached all events

                //Dettach to the needed events
                DettachEvents();

                // Request that the worker thread stop itself:
                workerObject.RequestStop();

                // Use the Join method to block the current thread  
                // until the object's thread terminates.
                workerThread.Join();
            }
            else
            {
                //No worker thread started and no attached events
                Log.Info("CentralizedDatabase: no running workerthread to stop!");
            }


            Log.Info("CentralizedDatabase: Stopped!");
            base.DeInit();
        }

       /// <summary>
        /// The method LoadConfiguration is called on plugin start and is deserializing the saved configuration.
        /// Database objects are created based on the configuration and stored in collections for the process lifetime.
        /// </summary>

        private int LoadConfiguration()
        {

            //Loading the plugins configuration.
            string strLocalDatabasePath = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) + @"\Team MediaPortal\MediaPortal\database\";
            int intDBCount = 0;

            //Get Mediaportal LOgLevel
            MediaPortal.Profile.Settings xmlreader = MediaPortalSettings;
            LogLevel = (Level)xmlreader.GetValueAsInt("general", "loglevel", 0);

            //Read Settings of plugin
            MPSettings objSettings = MPSettings.Instance;
            string strConfiguration = objSettings.GetValueAsString("CentralizedDatabase", "configuration", string.Empty);
            if (string.IsNullOrEmpty(strConfiguration))
            {
                if (mConfiguration == null) mConfiguration = new CentralizedDatabaseConfiguration();
                mConfiguration.mConfigurationEntries = new List<CentralizedDatabaseConfigurationEntry>();
            }
            else
            {
                mConfiguration = Utils.Deserialize(strConfiguration);
            }

            //Loading the configured values when a media item is considered watched.

            mWatchedPercentageVideoDatabase = objSettings.GetValueAsInt("movies", "playedpercentagewatched", 95);
            mMarkWatchedFilesVideoDatabase = objSettings.GetValueAsBool("movies", "markwatched", true);
            mWatchedPercentageTVSeriesDatabase = (int)DBOption.GetOptions(DBOption.cWatchedAfter);

            //Create object collections containing all configured databases which needs to be updated.

            foreach (CentralizedDatabaseConfigurationEntry objLoop in mConfiguration.mConfigurationEntries)
            {
                if (objLoop.mEnabled == true)
                {
                    //New Syncobject
                    SyncObject sObject = new SyncObject();

                    //try to get the correct enum value
                    sObject.SyncObjectType = EnumUtil.ParseEnum(objLoop.strDatabaseType, SyncObjectType.Unknown);
                    //backwards compatibility
                    if (sObject.SyncObjectType == SyncObjectType.Unknown) sObject.SyncObjectType = EnumUtil.GetValueFromDescription<CentralizedDatabase.SyncObjectType>(objLoop.strDatabaseType);

                    //Check if we have an correct db type
                    if (sObject.SyncObjectType != SyncObjectType.Unknown)
                    {
                        //yes add it to our collextion
                        Log.Info("CentralizedDatabase: LoadConfiguration: SyncObject loaded from config, Type '" + sObject.SyncObjectType.ToString() + "', source file/path '" + objLoop.strSourceFilePath + "', CopyAtStartup: '" + objLoop.mCopyAtStartup.ToString() + "'");

                        //Copy SyncObject at startup?
                        if (objLoop.mCopyAtStartup)
                        {
                            //We nust copy something
                            if ((sObject.SyncObjectType == SyncObjectType.MovingPictures_database) || (sObject.SyncObjectType == SyncObjectType.TVSeries_database) || (sObject.SyncObjectType == SyncObjectType.Video_database))
                            {
                                //We must copy the db file
                                UNCTools.UNCCopyFile(objLoop.strSourceFilePath, strLocalDatabasePath + Path.GetFileName(objLoop.strSourceFilePath));
                            }
                            else
                            {
                                if ((sObject.SyncObjectType == SyncObjectType.SyncFolder) || (sObject.SyncObjectType == SyncObjectType.SyncFolderWithDeletions))
                                {
                                    //we have to sync a folder
                                    UNCTools.UNCSyncFolder(objLoop.strSourceFilePath, objLoop.strDestFilePath, (sObject.SyncObjectType == SyncObjectType.SyncFolderWithDeletions));
                                }
                            }
                        }

                        //File/Path Parameters
                        sObject.strSourceFilePath = objLoop.strSourceFilePath;
                        sObject.strDestFilePath = "";

                        //Add the SyncObject to the Collection
                        colSyncObjects.Add(sObject);

                        //increase databyase types
                        intDBCount++;

                    }
                    else
                    {
                        //no dont add it to our collextion
                        Log.Warn("CentralizedDatabase: LoadConfiguration: unknown SyncObject with Type '" + objLoop.strDatabaseType + "' ignored, source file/path '" + objLoop.strSourceFilePath + "'");
                    }
                }

            }

            //Resturn the added SyncObjects
            return intDBCount;
        }

        #endregion

        #region Event Registration / Unregistration

        /// <summary>
        /// Methods for attach/dettach to the needed Mediaportal/Plugins events
        /// </summary>

        void AttachEvents()
        {
            GUIWindowManager.Receivers += new SendMessageHandler(OnGUIMessageReceived);
            TVSeriesPlugin.ToggleWatched += new TVSeriesPlugin.ToggleWatchedEventDelegate(OnTVSeriesToggledWatched);
            MovingPicturesCore.DatabaseManager.ObjectUpdatedEx += new DatabaseManager.ObjectUpdatedDelegate(OnMovingPicturesDatabaseUpdated);
            MovingPicturesCore.DatabaseManager.ObjectInserted += new DatabaseManager.ObjectAffectedDelegate(OnMovingPicturesDatabaseInserted);
            g_Player.PlayBackEnded += OnPlayBackEnded;
            g_Player.PlayBackChanged += OnPlayBackChanged;
            g_Player.PlayBackStopped += OnPlayBackStopped;
        }

        void DettachEvents()
        {
            GUIWindowManager.Receivers -= new SendMessageHandler(OnGUIMessageReceived);
            TVSeriesPlugin.ToggleWatched -= new TVSeriesPlugin.ToggleWatchedEventDelegate(OnTVSeriesToggledWatched);
            MovingPicturesCore.DatabaseManager.ObjectUpdatedEx -= new DatabaseManager.ObjectUpdatedDelegate(OnMovingPicturesDatabaseUpdated);
            MovingPicturesCore.DatabaseManager.ObjectInserted -= new DatabaseManager.ObjectAffectedDelegate(OnMovingPicturesDatabaseInserted);
            g_Player.PlayBackEnded -= OnPlayBackEnded;
            g_Player.PlayBackChanged -= OnPlayBackChanged;
            g_Player.PlayBackStopped -= OnPlayBackStopped;
        }

        #endregion

        #region Mediaportal.GUI.Library.GUIWindowManager events

        /// <summary>
        /// The method OnGUIMessageReceived is listening for messages indicating that a media playback started and by whom.
        /// This information is used to determine which database needs to be updated after the media playback stopped.
        /// </summary>

        private void OnGUIMessageReceived(GUIMessage objMessage)
        {
            if (objMessage.Message == GUIMessage.MessageType.GUI_MSG_PLAYBACK_STARTED)
            {
                Log.Debug("CentralizedDatabase: Encountered message 'GUI_MSG_PLAYBACK_STARTED' for WindowId '" + GUIWindowManager.GetPreviousActiveWindow() + "'.");
                switch (GUIWindowManager.GetPreviousActiveWindow())
                {
                    case 6:
                    case 25:
                    case 2003:
                        CurrentSyncObjectType = SyncObjectType.Video_database;
                        break;

                    case 2005:
                        //MovingPictures, set CurrentSyncObjectType to SyncObjectType.Unknown so the user dont gets an warning and all gPlayer events will be ignored because MovingPictures works with events on function OnMovingPicturesDatabaseUpdated & OnMovingPicturesDatabaseInserted
                        CurrentSyncObjectType = SyncObjectType.Unknown;
                        break;


                    case 9811:
                        CurrentSyncObjectType = SyncObjectType.TVSeries_database;
                        break;
                    default:
                        {
                            CurrentSyncObjectType = SyncObjectType.Unknown;
                            Log.Warn("CentralizedDatabase: Encountered WindowId '" + GUIWindowManager.GetPreviousActiveWindow() + "' which has no SyncObjectType assigned.");
                            break;
                        }
                }
            }
        }

        #endregion

        #region MediaPortal.Player.g_player events

        /// <summary>
        /// This region defindes the methods to be run on triggering of hooked events.
        /// Based on the object which started the media playback it is decided which update method needs to be called.
        /// </summary>

        private void OnPlayBackEnded(g_Player.MediaType enuType, string strFileName)
        {
            SyncObjectEvent curEvent = new SyncObjectEvent();

            if (enuType == g_Player.MediaType.Video)
            {
                Log.Debug("CentralizedDatabase: 'g_Player.PlayBackEnded' event with SyncObjectType '" + CurrentSyncObjectType.ToString() + "' occured for file '" + strFileName + "'.");

                //Add nedded Watched Event data
                curEvent.EventType = EventType.Ended;
                curEvent.SyncObject.SyncObjectType = CurrentSyncObjectType;
                curEvent.strFileName = strFileName;
                curEvent.intResumeTime = 0;
                curEvent.intWatched = 0;
                curEvent.bolUse_gPlayer = true;

                //Enqueue Event
                FireSyncObjectEvent(curEvent);
            }
        }

        private void OnPlayBackChanged(g_Player.MediaType enuType, int intStopTime, string strFileName)
        {
            SyncObjectEvent curEvent = new SyncObjectEvent();

            if (enuType == g_Player.MediaType.Video)
            {
                Log.Debug("CentralizedDatabase: 'g_Player.PlayBackChanged' event with SyncObjectType '" + CurrentSyncObjectType.ToString() + "' occured for file '" + strFileName + "'.");

                //Add nedded Watched Event data
                curEvent.EventType = EventType.StopOrChanged;
                curEvent.SyncObject.SyncObjectType = CurrentSyncObjectType;
                curEvent.strFileName = strFileName;
                curEvent.intResumeTime = intStopTime;
                curEvent.intWatched = 0;
                curEvent.bolUse_gPlayer = true;

                //Enqueue Event
                FireSyncObjectEvent(curEvent);
            }
        }

        private void OnPlayBackStopped(g_Player.MediaType enuType, int intStopTime, string strFileName)
        {
            SyncObjectEvent curEvent = new SyncObjectEvent();

            if (enuType == g_Player.MediaType.Video)
            {
                Log.Debug("CentralizedDatabase: 'g_Player.PlayBackStopped' event with SyncObjectType '" + CurrentSyncObjectType.ToString() + "' occured for file '" + strFileName + "'.");

                //Add nedded Watched Event data
                curEvent.EventType = EventType.StopOrChanged;
                curEvent.SyncObject.SyncObjectType = CurrentSyncObjectType;
                curEvent.strFileName = strFileName;
                curEvent.intResumeTime = intStopTime;
                curEvent.intWatched = 0;
                curEvent.bolUse_gPlayer = true;

                //Enqueue Event
                FireSyncObjectEvent(curEvent);
            }
        }

        #endregion

        #region WindowPlugins.GUITVSeries.TVSeriesPlugin events

        /// <summary>
        /// The method OnTVSeriesToggledWatched is listening for messages indicating that a episode was toggled watched using the menu in MediaPortal.
        /// This information is used to set the information related to Watched
        /// </summary>
        /// 

        private void OnTVSeriesToggledWatched(DBSeries objSeries, List<DBEpisode> lstDBEpisodes, bool bolWatched)
        {
            SyncObjectEvent curEvent = new SyncObjectEvent();

            foreach (DBEpisode objLoop in lstDBEpisodes)
            {
                Log.Debug("CentralizedDatabase: OnTVSeriesToggledWatched: The Watched Status for file '" + objLoop[DBEpisode.cFilename] + "' was toggled to '" + bolWatched + "',");

                //Add nedded Watched Event data
                curEvent.EventType = EventType.Toggle;
                curEvent.SyncObject.SyncObjectType = SyncObjectType.TVSeries_database;
                curEvent.strFileName = objLoop[DBEpisode.cFilename];
                curEvent.intResumeTime = 0;
                curEvent.intWatched = Convert.ToInt32(bolWatched);
                curEvent.bolUse_gPlayer = false;

                //Enqueue Event
                FireSyncObjectEvent(curEvent);
            }
        }

        #endregion

        #region MediaPortal.Plugins.MovingPictures events

        /// <summary>
        /// This region defindes the methods which will be called when MovingPictures updates or insert something in its database.
        /// Its used to get all the information needed for syncing it to the remote db.
        /// </summary>

        //OnMovingPicturesDatabaseUpdated, will be fired when an MovingPictures database object is updated
        private void OnMovingPicturesDatabaseUpdated(DatabaseTable dbObject, TableUpdateInfo ui)
        {
            SyncObjectEvent curEvent = new SyncObjectEvent();
            byte[] bteTmpResumeData = new byte[] { };

            // If it is user settings for a movie
            if (dbObject.GetType() != typeof(DBUserMovieSettings))
            {
                //Log.Debug("CentralizedDatabase: OnMovingPicturesDatabaseUpdated: unknown object type: '" + dbObject.GetType().ToString() + "', event dropped!");      // to much logs
                return;
            }

            //Cast to DBUserMovieSettings object and get movie details
            DBUserMovieSettings userMovieSettings = (DBUserMovieSettings)dbObject;
            DBMovieInfo movie = userMovieSettings.AttachedMovies[0];

            //check if userMovieSettings.ResumeData is null or empty string
            //if that is the case reinitialize userMovieSettings.ResumeData with an empty byte array to prevent null exception when accessing userMovieSettings.ResumeData.Data
            //this should be fixed in ByteArray.cs of Cornerstone. There is access to _data.length and NO null check before!
            if ((userMovieSettings.ResumeData == null) || (userMovieSettings.ResumeData.ToString() == ""))
            {
                userMovieSettings.ResumeData = new ByteArray(bteTmpResumeData);
            }

            //Debug
            Log.Debug("CentralizedDatabase: OnMovingPicturesDatabaseUpdated: received DBUserMovieSettings data for file '" + movie.LocalMedia[0].FullPath + "':" +
                                                                "ID: '" + userMovieSettings.ID.ToString() + "', " +
                                                                "UserID: '" + userMovieSettings.User.ID.ToString() + "', " +
                                                                "UserRating: '" + userMovieSettings.UserRating.ToString() + "', " +
                                                                "WatchedCount: '" + userMovieSettings.WatchedCount.ToString() + "', " +
                                                                "ResumePart: '" + userMovieSettings.ResumePart.ToString() + "', " +
                                                                "ResumeTime: '" + userMovieSettings.ResumeTime.ToString() + "', " +
                                                                "ResumeTitleBD: '" + userMovieSettings.ResumeTitleBD.ToString() + "', " +
                                                                "bteResumeData: '" + userMovieSettings.ResumeData.ToString() + "'"
                                                                );
            //Add nedded Watched Event data
            curEvent.EventType = EventType.Update;
            curEvent.SyncObject.SyncObjectType = SyncObjectType.MovingPictures_database;
            curEvent.strFileName = movie.LocalMedia[0].FullPath;
            curEvent.intWatched = userMovieSettings.WatchedCount;
            curEvent.intResumeTime = userMovieSettings.ResumeTime;
            curEvent.bteResumeData = userMovieSettings.ResumeData.Data;
            curEvent.intResume_BDTitle = userMovieSettings.ResumeTitleBD;
            curEvent.intnullID = userMovieSettings.ID;
            curEvent.intnullUserID = userMovieSettings.User.ID; ;
            curEvent.intnullUserRating = userMovieSettings.UserRating;
            curEvent.intResumePart = userMovieSettings.ResumePart;
            //Dont automatically add the gPlayer data in the function FireSyncObjectEvent -> we have all data here that we need -> set the data manually
            curEvent.bolUse_gPlayer = false;

            //Enqueue Event
            FireSyncObjectEvent(curEvent);
        }

        //OnMovingPicturesDatabaseInserted, will be fired when an MovingPictures database object is inserted
        private void OnMovingPicturesDatabaseInserted(DatabaseTable dbObject)
        {
            SyncObjectEvent curEvent = new SyncObjectEvent();

            // If it is user settings for a movie
            if (dbObject.GetType() != typeof(DBWatchedHistory))
            {
                //Log.Debug("CentralizedDatabase: OnMovingPicturesDatabaseInserted: dbObject.GetType != DBWatchedHistory, event dropped!");      // to much logs
                return;
            }

            //Cast to DBWatchedHistory object and get movie details
            DBWatchedHistory watchedHistory = (DBWatchedHistory)dbObject;

            //Debug
            Log.Debug("CentralizedDatabase: OnMovingPicturesDatabaseInserted: received DBWatchedHistory data for file '" + watchedHistory.Movie.LocalMedia[0].FullPath + "':" +
                                                                "ID: '" + watchedHistory.ID.ToString() + "', " +
                                                                "UserID: '" + watchedHistory.User.ID.ToString() + "', " +
                                                                "MovieID: '" + watchedHistory.Movie.ID.ToString() + "', " +
                                                                "DateWatched UTC: '" + TimeZone.CurrentTimeZone.ToUniversalTime(watchedHistory.DateWatched).ToString() + "'"
                                                                );

            //Add nedded Watched Event data
            curEvent.EventType = EventType.Insert;
            curEvent.SyncObject.SyncObjectType = SyncObjectType.MovingPictures_database;
            curEvent.strFileName = watchedHistory.Movie.LocalMedia[0].FullPath;
            curEvent.intnullID = watchedHistory.ID;
            curEvent.intnullUserID = watchedHistory.User.ID;
            curEvent.intnullMovieID = watchedHistory.Movie.ID;
            curEvent.dtDateWatched = watchedHistory.DateWatched;
            //We dont need any gPlayer Data
            curEvent.bolUse_gPlayer = false;

            //Enqueue Event
            FireSyncObjectEvent(curEvent);
        }


        #endregion

        #region WorkerThread

        /// <summary>
        /// In this region the WorkerThread functions will be defined
        /// It consumes the Queued SyncObjectEvents and doesnt interrupt the GUI.
        /// </summary>

        public class WorkerThread
        {
            // This method will be called when the thread is started. 
            public void DoWork()
            {
                SyncObjectEvent evt;
                int iSleepMs = 10, res, i;
                string strUNCPath;

                Log.Debug("CentralizedDatabase: WorkerThread started!");
                while (!_shouldStop)
                {
                    if (SyncObjectsEventQueue.TryDequeue(out evt))
                    {
                        if (evt.dtNextCheck <= DateTime.Now)
                        {
                            res = 0;

                            //we should process this item now
                            Log.Debug("CentralizedDatabase: WorkerThread: New SyncObject event to process: " +
                                        "EventType: '" + evt.EventType.ToString() + "' - " +
                                        "dtNextCheck: '" + evt.dtNextCheck.ToString("HH:mm:ss.fff tt") + "' - " +
                                        "SyncObject.Type: '" + evt.SyncObject.SyncObjectType.ToString() + "' - " +
                                        "SyncObject.strSourceFilePath: '" + evt.SyncObject.strSourceFilePath + "' - " +
                                        "SyncObject.strDestFilePath '" + evt.SyncObject.strDestFilePath + "' - " +
                                        "strFileName: '" + evt.strFileName + "' - " +
                                        "intWatched: '" + evt.intWatched.ToString() + "' - " +
                                        "intResumeTime: '" + evt.intResumeTime.ToString() + "' - " +
                                        "strCurrentFile: '" + evt.strCurrentFile + "' - " +
                                        "intResume_BDTitle: '" + evt.intResume_BDTitle.ToString() + "' - " +
                                        "dDuration: '" + evt.dDuration.ToString() + "' - " +
                                        "dCurrentPosition: '" + evt.dCurrentPosition.ToString() + "' - " +
                                        "bolIsDVDMenu: '" + evt.bolIsDVDMenu.ToString() + "' - " +
                                        "intID: '" + evt.intnullID.ToString() + "' - " +
                                        "intUserID: '" + evt.intnullUserID.ToString() + "' - " +
                                        "intUserRating: '" + evt.intnullUserRating.ToString() + "' - " +
                                        "intnullMovieID: '" + evt.intnullMovieID.ToString() + "' - " +
                                        "dtDateWatched: '" + evt.dtDateWatched.ToString() + "' - " +
                                        "intResumePart: '" + evt.intResumePart.ToString() + "' - " +
                                        "bteResumeData: '" + ByteArrayToString(evt.bteResumeData) + "' - " +
                                        "intRetrys: '" + evt.intRetrys.ToString() + "'"
                                        );

                            
                            //Check if the strSourceFilePath of the SyncObjectEvent exists (is host online and does the file exists)
                            strUNCPath = UNCTools.UNCFileFolderOnline(evt.SyncObject.strSourceFilePath);
                            if (strUNCPath != "")
                            {
                                //the host of SyncObject.strSourceFilePath is online

                                //Process the watchedevent
                                switch (evt.SyncObject.SyncObjectType)
                                {
                                    case SyncObjectType.TVSeries_database:
                                        res = ProcessMPTVSeriesSyncObjectEvent(evt);
                                        break;

                                    case SyncObjectType.MovingPictures_database:
                                        res = ProcessMovingPicturesSyncObjectEvent(evt);
                                        break;

                                    case SyncObjectType.Video_database:
                                        res = ProcessMPVideoSyncObjectEvent(evt);
                                        break;

                                    default:
                                        Log.Debug("CentralizedDatabase: WorkerThread: dropped event with unknown SyncObjectType!");
                                        break;


                                }

                            }
                            else
                            {
                                //the host of SyncObject.strSourceFilePath is offline, reschedule?
                                Log.Info("CentralizedDatabase: WorkerThread: host for file/folder '" + evt.SyncObject.strSourceFilePath + "' is offline.");

                                //We should reschedule/retrey the event
                                res = -1;
                            }


                            //check result and reschedule/retry if needed
                            if (res < 0)
                            {
                                //We should reschedule/retrey the event

                                if (evt.intRetrys > 0)
                                {
                                    evt.intRetrys--;
                                    evt.dtNextCheck = DateTime.Now.AddSeconds(intEventRetryTimeSeconds);   //Retry in X Seconds
                                    SyncObjectsEventQueue.Enqueue(evt);                                    //Event should be rescheduled
                                    Log.Info("CentralizedDatabase: WorkerThread: event scheduled in " + intEventRetryTimeSeconds.ToString() + " seconds, retries to go '" + evt.intRetrys.ToString() + "'");
                                }
                                else
                                {
                                    Log.Info("CentralizedDatabase: WorkerThread: event dropped after 3 retries!");
                                }
                            }

                        }
                        else
                        {
                            //Event should be processed later (dont decrease retrys), readd it to queue
                            SyncObjectsEventQueue.Enqueue(evt);
                        }
                    }

                    //Minimal sleep is 10ms to give other proceses cpu time
                    if (SyncObjectsEventQueue.Count == 0)
                    {
                        iSleepMs = 900;       //SleepTime when there are no events = ~1000ms
                    }
                    else
                    {
                        iSleepMs = 100;       //SleepTime when there are other events = ~200ms
                    }

                    //Sleep until we get a notification about a new event or our sleep time is over.
                    for (i = 0; i < ((iSleepMs / 100) + 1); i++)
                    {
                        Thread.Sleep(100);
                        if (_newevent)
                        {
                            _newevent = false;
                            break;
                        }
                    }
                }
                Log.Debug("CentralizedDatabase: WorkerThread: terminating gracefully.");
            }
            public void RequestStop()
            {
                _shouldStop = true;
            }
            public void NotifyNewEvent()
            {
                _newevent = true;
            }
            // Volatile is used as hint to the compiler that this data 
            // member will be accessed by multiple threads. 
            private volatile bool _shouldStop = false;

            // Volatile is used as hint to the compiler that this data 
            // member will be accessed by multiple threads. 
            private volatile bool _newevent = false;

        }

        #endregion

        #region Private methods


        //ByteArrayToString, helper function to convert byte array to a readable format
        private static string ByteArrayToString(byte[] ba)
        {
            if (ba == null) return "";
            StringBuilder hex = new StringBuilder(ba.Length * 3);
            foreach (byte b in ba)
                hex.AppendFormat("{0:x2} ", b);
            return hex.ToString();
        }

        //Method FireSyncObjectEvent will be called on any Mediaportal Stop, change, toggle, db update or insert event and adds the needed data to the SyncObjectsEventQueue
        private void FireSyncObjectEvent(SyncObjectEvent evt)
        {
            //Add needed g_Player data if evt.bolUse_gPlayer is set
            if (evt.bolUse_gPlayer)
            {
                try
                {
                    evt.intResume_BDTitle = g_Player.SetResumeBDTitleState;
                    evt.dCurrentPosition = g_Player.Player.CurrentPosition;
                    evt.strCurrentFile = g_Player.CurrentFile;
                    evt.dDuration = g_Player.Player.Duration;
                    evt.bolIsDVDMenu = g_Player.IsDVDMenu;
                    g_Player.Player.GetResumeState(out evt.bteResumeData);
                }
                catch (Exception ex)
                {
                    Log.Error("CentralizedDatabase: FireSyncObjectEvent: exception err:{0} stack:{1}", ex.Message, ex.StackTrace);
                }
            }

            //DateTime when the item should be processed
            evt.dtNextCheck = DateTime.Now;

            //Enqueue Event for every configured SyncObject
            foreach (SyncObject objLoop in colSyncObjects)
            {
                if (objLoop.SyncObjectType == SyncObjectType.Unknown)
                {
                    Log.Debug("CentralizedDatabase: FireSyncObjectEvent: unknown SyncObjectType. event dropped!");
                    break;

                }
                else if (evt.SyncObject.SyncObjectType == objLoop.SyncObjectType)
                {
                    //we have found an matching SyncObjectType in our colSyncObjects -> Enqueue SyncObjectsEventQueue

                    //3 retrys
                    evt.intRetrys = intEventRetrys;

                    //Attach SyncObject data
                    evt.SyncObject = objLoop;

                    //Create a copy of the class -> needed because if we have more than one SyncObject of the dame type
                    //c# just stores the reference and we have the sae data in all events which will be sent to the workerthread
                    SyncObjectEvent evt_clone = new SyncObjectEvent(evt);

                    //Enqueue the SyncObject
                    SyncObjectsEventQueue.Enqueue(evt_clone);

                    if (workerThread != null)
                    {
                        //We have started the worker thread and attached all events

                        // notify the workerthread that there is a new object inserted in the Queue
                        workerObject.NotifyNewEvent();
                    }

                }

            }
        }

        #region Video databases

        /// <summary>
        /// Methods in this region are run if the media type is "MPVideo" and a gplayer event was triggered.
        /// The defined methods run the necessary commands to update all configured video databases.
        /// </summary>

        //Method ProcessMPVideoSyncObjectEvent is run when an event for videos databases should be processed
        //returns:
        //  1 = Infos written to given DB -> event could be cleared from queue
        //  0 = other error (ex. file not found in db, file does not exists...) -> event could be cleared from queue
        //  <0 = DB is locked by other user -> event should NOT be cleared from queue -> retry


        private static int ProcessMPVideoSyncObjectEvent(SyncObjectEvent evt)
        {
            bool bolStacked = false;
            //create db object & open it
            AdditionalVideoDatabase MPVideoDB = new AdditionalVideoDatabase(evt.SyncObject.strSourceFilePath);

            bool bolUpdated = false;
            ArrayList alsFiles = new ArrayList();
            int intDuration = 0;
            int intTotalDuration = 0;
            int intPlayTimePercentage = 0;

            //Get MovieID and all its correlated media file(s).

            int intMovieId = MPVideoDB.GetMovieId(evt.strFileName);
            if (intMovieId == -1)
            {
                Log.Warn("CentralizedDatabase: ProcessMPVideoSyncObjectEvent: File '" + evt.strFileName + "' is not available in database '" + MPVideoDB.DatabaseName + "'.");
                MPVideoDB.Dispose();
                return 0;
            }
            else
            {
                MPVideoDB.GetFilesForMovie(intMovieId, ref alsFiles);
            }

            //Check if MovieID consists of several media files.

            if (alsFiles.Count <= 0)
            {
                Log.Warn("CentralizedDatabase: ProcessMPVideoSyncObjectEvent: File '" + evt.strFileName + "' is not available in database '" + MPVideoDB.DatabaseName + "'.");
                MPVideoDB.Dispose();
                return 0;
            }
            else if (alsFiles.Count > 1)
            {
                bolStacked = true;
            }

            //Calculates the total duration of all media files of the MovieID.

            foreach (string strLoop in alsFiles)
            {
                intTotalDuration += MPVideoDB.GetVideoDuration(MPVideoDB.GetFileId(strLoop));
            }

            //do calculations depending on the EventType
            switch (evt.EventType)
            {

                case EventType.Ended:

                    //Resets the MovieStopTime and the ResumeData for the media file which was last played.

                    for (int intLoop = 0; intLoop < alsFiles.Count; intLoop++)
                    {
                        string strFilePath = (string)alsFiles[intLoop];
                        byte[] bteResumeData = null;
                        int intFileId = MPVideoDB.GetFileId(strFilePath);
                        if (intFileId < 0)
                        {
                            break;
                        }
                        MPVideoDB.GetMovieStopTimeAndResumeData(intFileId, out bteResumeData, evt.intResume_BDTitle);
                        MPVideoDB.SetMovieStopTimeAndResumeData(intFileId, 0, bteResumeData, evt.intResume_BDTitle);
                        bolUpdated = true;
                    }

                    //Calculates the Watched percentage of the movie based on all media items correlated.

                    if (bolStacked && intTotalDuration != 0)
                    {
                        for (int i = 0; i < alsFiles.Count; i++)
                        {
                            int intFileId = MPVideoDB.GetFileId((string)alsFiles[i]);
                            if (evt.strFileName != (string)alsFiles[i])
                            {
                                intDuration += MPVideoDB.GetVideoDuration(intFileId);
                                continue;
                            }
                            intPlayTimePercentage = (int)(100 * (intDuration + evt.dCurrentPosition) / intTotalDuration);
                            break;
                        }
                    }
                    else
                    {
                        intPlayTimePercentage = 100;
                    }

                    break;

                case EventType.StopOrChanged:

                    //Calculates the Watched percentage of the movie based on all media items correlated.
                    if (bolStacked && intTotalDuration != 0)
                    {
                        for (int intLoop = 0; intLoop < alsFiles.Count; intLoop++)
                        {
                            if (evt.strCurrentFile != (string)alsFiles[intLoop])
                            {
                                intDuration += MPVideoDB.GetVideoDuration(MPVideoDB.GetFileId((string)alsFiles[intLoop]));
                                continue;
                            }
                            intPlayTimePercentage = (100 * (intDuration + evt.intResumeTime) / intTotalDuration);
                            break;
                        }
                    }
                    else
                    {
                        if (evt.dDuration >= 1)
                        {
                            intPlayTimePercentage = (int)Math.Ceiling((evt.intResumeTime / evt.dDuration) * 100);
                        }
                    }

                    //Sets the Watched status and correlated for the media file which was last played.

                    for (int intLoop = 0; intLoop < alsFiles.Count; intLoop++)
                    {
                        string strFilePath = (string)alsFiles[intLoop];
                        int intFileId = MPVideoDB.GetFileId(strFilePath);
                        intMovieId = MPVideoDB.GetMovieId(strFilePath);

                        //Check if a DVD/Blueray was played and set the Watched status and correlated according to that.

                        if (evt.bolIsDVDMenu)
                        {
                            MPVideoDB.SetMovieStopTimeAndResumeData(intFileId, 0, null, evt.intResume_BDTitle);
                            MPVideoDB.SetMovieWatchedStatus(intMovieId, true, 100);
                            MPVideoDB.MovieWatchedCountIncrease(intMovieId);
                        }

                        //Check if the media file currently played is the one in the loop and set the Watched status and correlated according to that.

                        else if ((evt.strFileName.Trim().ToLowerInvariant().Equals(strFilePath.Trim().ToLowerInvariant())) && (evt.intResumeTime > 0))
                        {
                            MPVideoDB.GetMovieStopTimeAndResumeData(intFileId, out evt.bteResumeData, evt.intResume_BDTitle);
                            MPVideoDB.SetMovieStopTimeAndResumeData(intFileId, evt.intResumeTime, evt.bteResumeData, evt.intResume_BDTitle);

                            //Updates the Watched status for all media files based on the configuration done for the video database.

                            if (intPlayTimePercentage >= mWatchedPercentageVideoDatabase)
                            {
                                MPVideoDB.SetMovieWatchedStatus(intMovieId, true, intPlayTimePercentage);
                                MPVideoDB.MovieWatchedCountIncrease(intMovieId);
                                bolUpdated = true;
                            }
                            else
                            {
                                int intPercent = 0;
                                int intTimesWatched = 0;
                                bool bolWatched = MPVideoDB.GetMovieWatchedStatus(intMovieId, out intPercent, out intTimesWatched);
                                MPVideoDB.SetMovieWatchedStatus(intMovieId, bolWatched, intPlayTimePercentage);
                                bolUpdated = true;
                            }
                        }
                        else
                        {
                            MPVideoDB.DeleteMovieStopTime(intFileId);
                        }
                    }

                    break;

                case EventType.Toggle:
                default:
                    Log.Debug("CentralizedDatabase: ProcessMPVideoSyncObjectEvent: unkown EventType: " + evt.EventType.ToString());
                    break;

            }



            //Updates the Watched status based on the configuration done for the video database.
            if (mMarkWatchedFilesVideoDatabase)
            {
                IMDBMovie objIMDBMovie = new IMDBMovie();
                MPVideoDB.GetMovieInfoById(intMovieId, ref objIMDBMovie);
                if (!objIMDBMovie.IsEmpty)
                {

                    //Updates the Watched status for all media files based on the configuration done for the video database. 
                    if (intPlayTimePercentage >= mWatchedPercentageVideoDatabase)
                    {
                        objIMDBMovie.Watched = 1;

                        if (evt.EventType == EventType.Ended)
                        {
                            MPVideoDB.SetWatched(objIMDBMovie);
                            MPVideoDB.SetMovieWatchedStatus(intMovieId, true, intPlayTimePercentage);
                            MPVideoDB.MovieWatchedCountIncrease(intMovieId);
                            MPVideoDB.SetDateWatched(objIMDBMovie);
                        }
                        else if (evt.EventType == EventType.Ended)
                        {
                            objIMDBMovie.DateWatched = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                            MPVideoDB.SetMovieInfoById(intMovieId, ref objIMDBMovie);
                        }
                        bolUpdated = true;
                    }
                    else if (evt.EventType == EventType.Ended)
                    {
                        int intPercent = 0;
                        int intTimesWatched = 0;
                        bool bolWatched = MPVideoDB.GetMovieWatchedStatus(intMovieId, out intPercent, out intTimesWatched);
                        MPVideoDB.SetMovieWatchedStatus(intMovieId, bolWatched, intPlayTimePercentage);
                        bolUpdated = true;
                    }



                }
            }

            //Check if update was successfull and write to media portal log.

            if (bolUpdated == true)
            {
                Log.Info("CentralizedDatabase: ProcessMPVideoSyncObjectEvent: Information for file '" + evt.strFileName + "' was updated in database '" + MPVideoDB.DatabaseName + "'.");
            }
            MPVideoDB.Dispose();

            //OK, clear event from queue
            return 1;
        }



        #endregion


        #region TVSeries databases

        /// <summary>
        /// Methods in this region are run if the media type is "MPTVSeries" or the trigger was an event related to "MPTVSeries".
        /// The defined methods run the necessary commands to update all configured video databases.
        /// </summary>


        //Method ProcessMPTVSeriesSyncObjectEvent is run when an event for MPTVSeries databases should be processed
        //returns:
        //  1 = Infos written to given DB -> event could be cleared from queue
        //  0 = other error (ex. file not found in db, file does not exists...) -> event could be cleared from queue
        //  <0 = DB is locked by other user -> event should NOT be cleared from queue -> retry

        private static int ProcessMPTVSeriesSyncObjectEvent(SyncObjectEvent evt)
        {
            int intPlayTimePercentage = 0;
            //create db object & open it
            AdditionalTVSeriesDatabase TVSeriesDB = new AdditionalTVSeriesDatabase(evt.SyncObject.strSourceFilePath);

            bool bolUpdated = false;
            ArrayList alsCompositeIds = new ArrayList();

            //Get CompositeId(s).

            string strCompositeId = TVSeriesDB.GetCompositeId(evt.strFileName);
            if (strCompositeId == string.Empty)
            {
                Log.Warn("CentralizedDatabase: File '" + evt.strFileName + "' is not available in database '" + TVSeriesDB.DatabaseName + "'.");
                TVSeriesDB.Dispose();
                return 0;
            }
            else
            {
                TVSeriesDB.GetCompositeIdsForEpisode(strCompositeId, ref alsCompositeIds);
            }
            if (alsCompositeIds.Count <= 0)
            {
                Log.Warn("CentralizedDatabase: File '" + evt.strFileName + "' is not available in database '" + TVSeriesDB.DatabaseName + "'.");
                TVSeriesDB.Dispose();
                return 0;
            }

            //Calculates the Watched percentage of the episode.

            if ((evt.dDuration >= 1) && (evt.EventType == EventType.StopOrChanged))
            {
                intPlayTimePercentage = (int)Math.Ceiling((evt.intResumeTime / evt.dDuration) * 100);
            }
            else if (evt.EventType == EventType.Ended)
            {
                intPlayTimePercentage = 100;
            }

            //Updates the Watched status for all CompositeIds.

            for (int intLoop = 0; intLoop < alsCompositeIds.Count; intLoop++)
            {
                strCompositeId = (string)alsCompositeIds[intLoop];
                bool bolWatched = false;
                string strWatchedDate;
                int intStopTime;

                //Check if episode was already watched.

                TVSeriesDB.GetEpisodeWatchedStatus(strCompositeId, out bolWatched, out strWatchedDate, out intStopTime);

                //Updates the Watched status based on the configuration done for the tvseries database

                if (((evt.EventType != EventType.Toggle) && (intPlayTimePercentage >= mWatchedPercentageTVSeriesDatabase)) || ((evt.EventType == EventType.Toggle) && (bolWatched == false && evt.intWatched == 1)))
                {
                    if (((evt.EventType != EventType.Toggle) && (bolWatched == false)) || ((evt.EventType == EventType.Toggle) && (bolWatched == false && evt.intWatched == 1)))
                    {

                        //Update the Watched status for the episodes and correlated it is unwatched.

                        TVSeriesDB.SetEpisodeWatchedStatus(strCompositeId, true, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), 0, true);
                        if (evt.EventType == EventType.Toggle) TVSeriesDB.EpisodePlayCountIncrease(strCompositeId, true);
                        string strSeasonId;
                        bool bolSeasonWatched = false;
                        TVSeriesDB.GetSeasonWatchedStatus(strCompositeId, out strSeasonId, out bolSeasonWatched);
                        if (bolSeasonWatched == false)
                        {

                            //Update the Unwatched episodes count for the season if it is unwatched.

                            TVSeriesDB.SeasonUnWatchedCountDecrease(strSeasonId);
                            string strSeriesId;
                            bool bolSeriesWatched = false;
                            TVSeriesDB.GetSeriesWatchedStatus(strCompositeId, out strSeriesId, out bolSeriesWatched);
                            if (bolSeriesWatched == false)
                            {

                                //Update the Unwatched episodes count for the series if it is unwatched.

                                TVSeriesDB.SeriesUnWatchedCountDecrease(strSeriesId);
                            }
                        }
                    }
                    else
                    {
                        if (evt.EventType == EventType.StopOrChanged) strWatchedDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                        TVSeriesDB.SetEpisodeWatchedStatus(strCompositeId, bolWatched, strWatchedDate, 0);
                    }
                    TVSeriesDB.EpisodePlayCountIncrease(strCompositeId);
                    bolUpdated = true;
                }
                else
                {
                    if (evt.EventType == EventType.Ended) intStopTime = 0;
                    if (evt.EventType == EventType.StopOrChanged) intStopTime = evt.intResumeTime;
                    if (evt.EventType == EventType.Toggle) bolWatched = Convert.ToBoolean(evt.intWatched);

                    //Update Watched State
                    TVSeriesDB.SetEpisodeWatchedStatus(strCompositeId, bolWatched, strWatchedDate, intStopTime);

                    if (evt.EventType == EventType.Ended) TVSeriesDB.EpisodePlayCountIncrease(strCompositeId);
                    bolUpdated = true;
                }
            }

            //Check if update was successfull and write to media portal log.

            if (bolUpdated == true)
            {
                Log.Info("CentralizedDatabase: Information for file '" + evt.strFileName + "' was updated in database '" + TVSeriesDB.DatabaseName + "'.");
            }
            TVSeriesDB.Dispose();

            //OK, clear event from queue
            return 1;
        }

        #endregion

        #region MovingPictures databases

        /// <summary>
        /// Methods in this region are run if the media type is "MovingPictures" or the trigger was an event related to "MovingPictures".
        /// The defined methods run the necessary commands to update all configured video databases.
        /// </summary>

        //Method ProcessMovingPicturesSyncObjectEvent is run when an event for moving pictures databases should be processed
        //returns:
        //  1 = Infos written to given DB -> event could be cleared from queue
        //  0 = other error (ex. file not found in db, file does not exists...) -> event could be cleared from queue
        //  <0 = DB is locked by other user -> event should NOT be cleared from queue -> retry

        private static int ProcessMovingPicturesSyncObjectEvent(SyncObjectEvent evt)
        {
            int iRes = -255;
            //create db object & open it
            AdditionalMovingPicturesDatabase MovingPicturesDB = new AdditionalMovingPicturesDatabase(evt.SyncObject.strSourceFilePath);

            //known Moving Pictures Eventtype?
            switch (evt.EventType)
            {
                case EventType.Update:
                    //Update DBUserMovieSettings table
                    iRes = MovingPicturesDB.UpdateDBUserMovieSettings(evt.intnullID, evt.intnullUserID, evt.intnullUserRating, evt.intWatched, evt.intResumePart, evt.intResumeTime, evt.bteResumeData, evt.intResume_BDTitle);
                    break;

                case EventType.Insert:
                    //Insert DBWatchedHistory table
                    iRes = MovingPicturesDB.InsertDBWatchedHistory(evt.intnullUserID, evt.intnullMovieID, evt.dtDateWatched);
                    break;

                default:
                    Log.Debug("CentralizedDatabase: ProcessMovingPicturesSyncObjectEvent: unkown eventtype: " + evt.EventType.ToString());
                    break;
            }

            //Check if update was successfull and write to media portal log.

            if (iRes == 1)
            {
                Log.Info("CentralizedDatabase: Information for file '" + evt.strFileName + "' was updated in database '" + MovingPicturesDB.DatabaseName + "'.");
            }
            else
            {
                Log.Warn("CentralizedDatabase: Information for file '" + evt.strFileName + "' was NOT updated in database '" + MovingPicturesDB.DatabaseName + "'. iRes= " + iRes.ToString());
            }

            //Dispose Database
            MovingPicturesDB.Dispose();

            //OK, clear event from queue
            return 1;
        }

        #endregion

        #endregion


    }
}