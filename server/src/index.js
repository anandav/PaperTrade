require('express-async-errors'); // Must be the first import

// Load .env file only in non-production environments
if (process.env.NODE_ENV !== 'production') {
    try {
        require('dotenv').config();
    } catch (error) {
        console.warn("dotenv not available, using existing environment variables");
    }
}

const express = require("express");
const cors = require("cors");
const app = express();
const mongoose = require("mongoose");
const helmet = require("helmet");
const strategyController = require("./controller/strategycontroller");
const portfolioCotroller = require("./controller/portfoliocotroller");
const tradeController = require("./controller/tradecontroller");
const splitPlanController = require("./controller/splitplancontroller");
const importController = require("./controller/importcontroller");

const dataProvider = require("./dataprovidercontroller/index");
// const authController = require("./controller/authcontroller");
const auth = require("./middleware/auth");
const logger = require("./common/logs");
const ApiError = require('./common/ApiError');
const errorHandler = require('./middleware/errorHandler');
const ConfigLoader = require('./configLoader');
const masterData = require('./common/masterData');

const swaggerUi = require('swagger-ui-express');
const swaggerDocument = require('./swagger.json');

// Async initialization function
async function startServer() {
    try {
        // Load configuration from Key Vault or .env
        const configLoader = new ConfigLoader();
        const config = await configLoader.initialize();

        const port = config.port;
        const enable_dataapi = config.enableDataApi;
        const conn_string = config.dbConnectionString;
        const jwt_secret = config.jwtSecret;

        global.appConfig = config;

        logger.info("port:", port);
        logger.info("enable_dataapi:", enable_dataapi);
        logger.info("conn_string:", conn_string ? "Provided" : "Not Provided");
        logger.info("jwt_secret:", jwt_secret ? "Provided" : "Not Provided");
        logger.info("log_level:", logger.getLevel());

        app.use(express.json());
        const allowedOrigins = [config.clientUri, 'http://localhost:8080', 'http://127.0.0.1:8080'];
        app.use(cors({ 
            origin: function (origin, callback) {
                // allow requests with no origin (like mobile apps or curl requests)
                if (!origin) return callback(null, true);
                if (allowedOrigins.indexOf(origin) === -1 && config.nodeEnv === 'production') {
                    var msg = 'The CORS policy for this site does not allow access from the specified Origin.';
                    return callback(new Error(msg), false);
                }
                return callback(null, true);
            },
            credentials: true 
        }));
        app.use(helmet());

        app.use('/api-docs', swaggerUi.serve, swaggerUi.setup(swaggerDocument));

        // // Auth routes
        // app.post("/auth/register", authController.register);
        // app.post("/auth/login", authController.login);

        const b2cAuthRoutes = require("./routes/b2cauth.js");
        const ciamAuthRoutes = require("./routes/ciamauth.js");

        // B2C Auth routes (login/logout branch to CIAM internally when AUTH_PROVIDER=ciam)
        app.use("/auth/b2c", b2cAuthRoutes);
        // CIAM callback (redirect_uri registered on the CIAM app registration)
        app.use("/auth/ciam", ciamAuthRoutes);

        app.use("/strategy", auth, strategyController);
        app.use("/portfolio", auth, portfolioCotroller);
        app.use("/trade", auth, tradeController);
        app.use("/splitplan", auth, splitPlanController);
        app.use("/import", auth, importController);

        app.get('/', function (req, res) {
            res.redirect("/api-docs");
        });

        if (enable_dataapi) {
            app.use("/data", dataProvider);
        } else {
            app.use("/data", (req, res) => {
                res.status(404).json({ "error": "Data endpoint is disabled" })
            });
        }

        // Handle 404 errors - this should be after all routes
        app.use((req, res, next) => {
            next(new ApiError(404, 'Not Found'));
        });

        // Global error handler - this must be the last middleware
        app.use(errorHandler);

        // Connect to MongoDB
        if (conn_string) {
            await mongoose.connect(conn_string);
            logger.info("MongoDB connected");
            masterData.start();
        } else {
            logger.error("Empty connection string!");
            throw new Error("Database connection string not provided");
        }

        // Start the server
        app.listen(port, () => {
            logger.info(`Service Started on port ${port}`);
            logger.info(`Environment: ${config.nodeEnv}`);
        });

    } catch (error) {
        logger.error("Failed to start server:", error);
        process.exit(1);
    }
}

// Start the server
startServer();
