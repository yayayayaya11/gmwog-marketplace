CREATE TABLE IF NOT EXISTS users (
    id INTEGER PRIMARY KEY,
    login TEXT NOT NULL COLLATE NOCASE UNIQUE,
    password_hash TEXT NOT NULL,
    role TEXT NOT NULL CHECK (role IN ('Customer', 'Admin'))
);

CREATE TABLE IF NOT EXISTS sessions (
    token_hash TEXT PRIMARY KEY,
    user_id INTEGER NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    expires_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS categories (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    name_key TEXT NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS products (
    id INTEGER PRIMARY KEY,
    category_id INTEGER NOT NULL REFERENCES categories(id),
    name TEXT NOT NULL,
    description TEXT NOT NULL,
    price INTEGER NOT NULL CHECK (price BETWEEN 1 AND 1000000000),
    photo TEXT NOT NULL,
    stock INTEGER NOT NULL CHECK (stock BETWEEN 0 AND 1000000),
    pack_size INTEGER CHECK (pack_size BETWEEN 1 AND 1000000),
    enabled INTEGER NOT NULL CHECK (enabled IN (0, 1))
);

CREATE TABLE IF NOT EXISTS pickup_points (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    address TEXT NOT NULL,
    enabled INTEGER NOT NULL CHECK (enabled IN (0, 1))
);

CREATE TABLE IF NOT EXISTS cart_items (
    user_id INTEGER NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    product_id INTEGER NOT NULL REFERENCES products(id),
    quantity INTEGER NOT NULL CHECK (quantity BETWEEN 1 AND 1000000),
    PRIMARY KEY (user_id, product_id)
);

CREATE TABLE IF NOT EXISTS favorites (
    user_id INTEGER NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    product_id INTEGER NOT NULL REFERENCES products(id),
    PRIMARY KEY (user_id, product_id)
);

CREATE TABLE IF NOT EXISTS reviews (
    user_id INTEGER NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    product_id INTEGER NOT NULL REFERENCES products(id),
    rating INTEGER NOT NULL CHECK (rating BETWEEN 1 AND 5),
    comment TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    PRIMARY KEY (user_id, product_id)
);

CREATE TABLE IF NOT EXISTS orders (
    id INTEGER PRIMARY KEY,
    user_id INTEGER NOT NULL REFERENCES users(id),
    created_at TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN
        ('Placed', 'Processing', 'Shipping', 'Ready', 'Received', 'Cancelled'))
);

CREATE TABLE IF NOT EXISTS order_delivery (
    order_id INTEGER PRIMARY KEY REFERENCES orders(id),
    address TEXT NOT NULL CHECK (length(trim(address)) > 0)
);

CREATE TABLE IF NOT EXISTS order_pickup (
    order_id INTEGER PRIMARY KEY REFERENCES orders(id),
    pickup_point_id INTEGER NOT NULL REFERENCES pickup_points(id),
    name_at_purchase TEXT NOT NULL,
    address_at_purchase TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS order_lines (
    order_id INTEGER NOT NULL REFERENCES orders(id),
    product_id INTEGER NOT NULL REFERENCES products(id),
    name_at_purchase TEXT NOT NULL,
    quantity INTEGER NOT NULL CHECK (quantity BETWEEN 1 AND 1000000),
    price_at_purchase INTEGER NOT NULL CHECK (price_at_purchase BETWEEN 1 AND 1000000000),
    PRIMARY KEY (order_id, product_id)
);

CREATE INDEX IF NOT EXISTS ix_orders_user_date ON orders(user_id, created_at);
CREATE INDEX IF NOT EXISTS ix_reviews_product ON reviews(product_id);
CREATE INDEX IF NOT EXISTS ix_products_category ON products(category_id);
CREATE INDEX IF NOT EXISTS ix_sessions_expires ON sessions(expires_at);

CREATE VIEW IF NOT EXISTS order_totals AS
SELECT order_id, SUM(quantity * price_at_purchase) AS total
FROM order_lines
GROUP BY order_id;

CREATE VIEW IF NOT EXISTS product_ratings AS
SELECT product_id, AVG(rating) AS rating, COUNT(*) AS reviews
FROM reviews
GROUP BY product_id;
