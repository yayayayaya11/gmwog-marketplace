USE [master];
GO
IF DB_ID(N'GmwogMarket') IS NULL
    CREATE DATABASE [GmwogMarket];
GO
USE [GmwogMarket];
GO
-- GMWOG schema
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock @Resource = N'GMWOG.Schema', @LockMode = N'Exclusive',
    @LockOwner = N'Transaction', @LockTimeout = 15000;
IF @lockResult < 0 THROW 51000, 'Could not lock the GMWOG schema.', 1;

IF OBJECT_ID(N'dbo.users', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.users (
        id bigint IDENTITY PRIMARY KEY,
        login nvarchar(32) COLLATE Latin1_General_100_CI_AS NOT NULL UNIQUE,
        password_hash nvarchar(256) NOT NULL,
        role varchar(8) NOT NULL CHECK (role IN ('Customer', 'Admin'))
    );

    CREATE TABLE dbo.sessions (
        token_hash varchar(64) COLLATE Latin1_General_100_BIN2 PRIMARY KEY,
        user_id bigint NOT NULL REFERENCES dbo.users(id) ON DELETE CASCADE,
        expires_at datetimeoffset(7) NOT NULL
    );

    CREATE TABLE dbo.categories (
        id bigint IDENTITY PRIMARY KEY,
        name nvarchar(100) NOT NULL,
        name_key nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE
    );

    CREATE TABLE dbo.products (
        id bigint IDENTITY PRIMARY KEY,
        category_id bigint NOT NULL REFERENCES dbo.categories(id),
        name nvarchar(120) NOT NULL,
        description nvarchar(2000) NOT NULL,
        price bigint NOT NULL CHECK (price BETWEEN 1 AND 1000000000),
        photo nvarchar(120) NOT NULL,
        stock int NOT NULL CHECK (stock BETWEEN 0 AND 1000000),
        pack_size int CHECK (pack_size BETWEEN 1 AND 1000000),
        enabled bit NOT NULL
    );

    CREATE TABLE dbo.pickup_points (
        id bigint IDENTITY PRIMARY KEY,
        name nvarchar(120) NOT NULL,
        address nvarchar(300) NOT NULL,
        enabled bit NOT NULL
    );

    CREATE TABLE dbo.cart_items (
        user_id bigint NOT NULL REFERENCES dbo.users(id) ON DELETE CASCADE,
        product_id bigint NOT NULL REFERENCES dbo.products(id),
        quantity int NOT NULL CHECK (quantity BETWEEN 1 AND 1000000),
        PRIMARY KEY (user_id, product_id)
    );

    CREATE TABLE dbo.favorites (
        user_id bigint NOT NULL REFERENCES dbo.users(id) ON DELETE CASCADE,
        product_id bigint NOT NULL REFERENCES dbo.products(id),
        PRIMARY KEY (user_id, product_id)
    );

    CREATE TABLE dbo.reviews (
        user_id bigint NOT NULL REFERENCES dbo.users(id) ON DELETE CASCADE,
        product_id bigint NOT NULL REFERENCES dbo.products(id),
        rating int NOT NULL CHECK (rating BETWEEN 1 AND 5),
        comment nvarchar(2000) NOT NULL,
        updated_at datetimeoffset(7) NOT NULL,
        PRIMARY KEY (user_id, product_id)
    );

    CREATE TABLE dbo.orders (
        id bigint IDENTITY PRIMARY KEY,
        user_id bigint NOT NULL REFERENCES dbo.users(id),
        created_at datetimeoffset(7) NOT NULL,
        status varchar(10) NOT NULL CHECK (status IN
            ('Placed', 'Processing', 'Shipping', 'Ready', 'Received', 'Cancelled'))
    );

    CREATE TABLE dbo.order_delivery (
        order_id bigint PRIMARY KEY REFERENCES dbo.orders(id),
        address nvarchar(300) NOT NULL CHECK (LEN(TRIM(address)) > 0)
    );

    CREATE TABLE dbo.order_pickup (
        order_id bigint PRIMARY KEY REFERENCES dbo.orders(id),
        pickup_point_id bigint NOT NULL REFERENCES dbo.pickup_points(id),
        name_at_purchase nvarchar(120) NOT NULL,
        address_at_purchase nvarchar(300) NOT NULL
    );

    CREATE TABLE dbo.order_lines (
        order_id bigint NOT NULL REFERENCES dbo.orders(id),
        product_id bigint NOT NULL REFERENCES dbo.products(id),
        name_at_purchase nvarchar(120) NOT NULL,
        quantity int NOT NULL CHECK (quantity BETWEEN 1 AND 1000000),
        price_at_purchase bigint NOT NULL CHECK (price_at_purchase BETWEEN 1 AND 1000000000),
        PRIMARY KEY (order_id, product_id)
    );

    CREATE INDEX ix_orders_user_date ON dbo.orders(user_id, created_at);
    CREATE INDEX ix_reviews_product ON dbo.reviews(product_id);
    CREATE INDEX ix_products_category ON dbo.products(category_id);
    CREATE INDEX ix_sessions_expires ON dbo.sessions(expires_at);

    EXEC(N'CREATE VIEW dbo.order_totals AS
        SELECT order_id, SUM(quantity * price_at_purchase) AS total
        FROM dbo.order_lines GROUP BY order_id');

    EXEC(N'CREATE VIEW dbo.product_ratings AS
        SELECT product_id, AVG(CONVERT(float, rating)) AS rating, COUNT(*) AS reviews
        FROM dbo.reviews GROUP BY product_id');

    INSERT dbo.categories(name, name_key) VALUES
        (N'Посуда', N'ПОСУДА'), (N'Текстиль', N'ТЕКСТИЛЬ'), (N'В дорогу', N'В ДОРОГУ');

    INSERT dbo.products(category_id, name, description, price, photo, stock, pack_size, enabled)
    SELECT c.id, p.name, p.description, p.price, p.photo, p.stock, p.pack_size, 1
    FROM (VALUES
        (N'ПОСУДА', N'Керамическая кружка', N'Глазурованная кружка шалфейного цвета. Объём 350 мл.', 52000, N'mug.png', 14, NULL),
        (N'ТЕКСТИЛЬ', N'Кухонные полотенца', N'Мягкий лён натуральных оттенков. Размер 45 × 65 см.', 60000, N'towels.png', 9, 3),
        (N'В ДОРОГУ', N'Термобутылка', N'Бутылка из нержавеющей стали с двойными стенками. Объём 500 мл.', 129000, N'bottle.png', 4, NULL)
    ) AS p(category_key, name, description, price, photo, stock, pack_size)
    JOIN dbo.categories c ON c.name_key = p.category_key;

    INSERT dbo.pickup_points(name, address, enabled) VALUES
        (N'Арбат', N'Москва, ул. Арбат, 12', 1),
        (N'Сокол', N'Москва, Ленинградский проспект, 74', 1);
END;

COMMIT TRANSACTION;
