use std::collections::HashMap;

use glam::Vec3;

const MAX_INPUT_LENGTH: usize = 100;
const MAX_MESSAGES: usize = 100;

/// Сообщение чата (аналог `ChatMessage` из C#).
#[derive(Clone, Debug)]
pub struct ChatMessage {
    pub text: String,
    pub color: Vec3,
    pub time: f32,
}

impl ChatMessage {
    pub fn new(message_text: impl Into<String>, color: Vec3, time: f32) -> Self {
        Self {
            text: message_text.into(),
            color,
            time,
        }
    }
}

/// Чат: ввод с редактированием (курсор, слова), история и «живые»
/// сообщения (прогресс-бары) — полный перенос `Chat.cs`.
///
/// Отличие от C#: курссор считается в символах (`Vec<char>`), а не в
/// UTF-16-единицах — на практике (ASCII/кириллица) поведение идентично.
#[derive(Default)]
pub struct Chat {
    is_open: bool,
    input: Vec<char>,
    cursor_pos: usize,
    messages: Vec<ChatMessage>,
    live_messages: HashMap<String, usize>,
}

impl Chat {
    pub fn new() -> Self {
        Self::default()
    }

    pub fn is_open(&self) -> bool {
        self.is_open
    }

    pub fn input(&self) -> String {
        self.input.iter().collect()
    }

    pub fn cursor_pos(&self) -> usize {
        self.cursor_pos
    }

    pub fn messages(&self) -> &[ChatMessage] {
        &self.messages
    }

    pub fn open(&mut self) {
        self.is_open = true;
        self.cursor_pos = 0;
    }

    pub fn close(&mut self) {
        self.is_open = false;
        self.input.clear();
        self.cursor_pos = 0;
    }

    pub fn append_char(&mut self, c: char) {
        if self.input.len() < MAX_INPUT_LENGTH {
            self.input.insert(self.cursor_pos, c);
            self.cursor_pos += 1;
        }
    }

    pub fn backspace(&mut self) {
        if self.cursor_pos > 0 {
            self.input.remove(self.cursor_pos - 1);
            self.cursor_pos -= 1;
        }
    }

    pub fn move_cursor_left(&mut self) {
        if self.cursor_pos > 0 {
            self.cursor_pos -= 1;
        }
    }

    pub fn move_cursor_right(&mut self) {
        if self.cursor_pos < self.input.len() {
            self.cursor_pos += 1;
        }
    }

    pub fn move_cursor_left_word(&mut self) {
        if self.cursor_pos == 0 {
            return;
        }
        let mut pos = self.cursor_pos - 1;
        while pos > 0 && self.input[pos].is_whitespace() {
            pos -= 1;
        }
        if pos > 0 && self.input[pos].is_alphanumeric() {
            while pos > 0 && self.input[pos - 1].is_alphanumeric() {
                pos -= 1;
            }
        } else if pos > 0 {
            while pos > 0
                && !self.input[pos - 1].is_alphanumeric()
                && !self.input[pos - 1].is_whitespace()
            {
                pos -= 1;
            }
        }
        self.cursor_pos = pos;
    }

    pub fn move_cursor_right_word(&mut self) {
        if self.cursor_pos >= self.input.len() {
            return;
        }
        let mut pos = self.cursor_pos;
        let len = self.input.len();
        while pos < len && self.input[pos].is_whitespace() {
            pos += 1;
        }
        if pos < len && self.input[pos].is_alphanumeric() {
            while pos < len && self.input[pos].is_alphanumeric() {
                pos += 1;
            }
        } else if pos < len {
            while pos < len
                && !self.input[pos].is_alphanumeric()
                && !self.input[pos].is_whitespace()
            {
                pos += 1;
            }
        }
        self.cursor_pos = pos;
    }

    pub fn backspace_word(&mut self) {
        let old_pos = self.cursor_pos;
        self.move_cursor_left_word();
        if self.cursor_pos < old_pos {
            self.input.drain(self.cursor_pos..old_pos);
        }
    }

    pub fn move_cursor_home(&mut self) {
        self.cursor_pos = 0;
    }

    pub fn move_cursor_end(&mut self) {
        self.cursor_pos = self.input.len();
    }

    pub fn set_input(&mut self, new_input: &str) {
        let mut chars: Vec<char> = new_input.chars().collect();
        chars.truncate(MAX_INPUT_LENGTH);
        self.cursor_pos = chars.len();
        self.input = chars;
    }

    pub fn submit(&mut self) -> String {
        let submitted: String = self.input.drain(..).collect();
        self.cursor_pos = 0;
        self.is_open = false;
        submitted
    }

    pub fn add_message(&mut self, message_text: impl Into<String>, color: Vec3, time: f32) {
        // Обычные сообщения встают ПЕРЕД живыми (теми в конце списка), чтобы
        // не сдвигать их индексы.
        let insert_at = self.messages.len() - self.live_messages.len();
        self.messages
            .insert(insert_at, ChatMessage::new(message_text, color, time));
        if self.messages.len() > MAX_MESSAGES {
            self.messages.remove(0);
            // Индексы живых сообщений сдвинулись на одну строку влево.
            for index in self.live_messages.values_mut() {
                if *index > 0 {
                    *index -= 1;
                }
            }
            self.live_messages.retain(|_, i| *i > 0);
        }
    }

    /// «Живое» сообщение (например, прогресс-бар команды /genworld):
    /// текст обновляется в той же строке, а не плодит новые.
    /// Время фиксируется при первом показе — строка не "молодеет" при апдейтах.
    pub fn add_or_update_message(
        &mut self,
        key: &str,
        message_text: impl Into<String>,
        color: Vec3,
        time: f32,
    ) {
        match self.live_messages.get(key).copied() {
            None => {
                self.messages
                    .push(ChatMessage::new(message_text, color, time));
                self.live_messages
                    .insert(key.to_string(), self.messages.len() - 1);
            }
            Some(index) => {
                self.messages[index] = ChatMessage::new(message_text, color, time);
            }
        }
    }

    /// Освобождает слот живого сообщения: его последний текст остаётся в чате
    /// как обычное финальное сообщение, а оставшиеся живые сдвигаются на строку
    /// выше (индексы пересчитываются).
    pub fn release_message(&mut self, key: &str) {
        let Some(index) = self.live_messages.remove(key) else {
            return;
        };
        let final_ = self.messages[index].clone();
        for other in self.live_messages.values_mut() {
            if *other > index {
                *other -= 1;
            }
        }
        self.messages.remove(index);
        self.add_message(final_.text, final_.color, final_.time);
    }
}
